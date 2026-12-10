import asyncio
import json
import os
import uuid
from pathlib import Path

import decky

from lancommander import images, launcher, metacritic
from lancommander.installer import Installer

HOME = Path(decky.DECKY_USER_HOME)
SETTINGS = Path(decky.DECKY_PLUGIN_SETTINGS_DIR) / "settings.json"
RUNTIME = Path(decky.DECKY_PLUGIN_RUNTIME_DIR)
LISTING = RUNTIME / "games.json"
IMAGES = RUNTIME / "images"
CHOICES = RUNTIME / "choices"
RUN_SCRIPT = RUNTIME / "run-game.sh"
INSTALLS = RUNTIME / "installs"
DETAILS = RUNTIME / "details"
SAVES = RUNTIME / "saves"
ADDONS = RUNTIME / "addons"
SAVE_PROMPTS = RUNTIME / "save-prompts"
METACRITIC = RUNTIME / "metacritic"

# How many games' details are fetched at once for their images
DETAILS_AT_ONCE = 3


def plugin_version() -> str | None:
    version = getattr(decky, "DECKY_PLUGIN_VERSION", None)

    if version:
        return version

    package = read_json(Path(decky.DECKY_PLUGIN_DIR) / "package.json") or {}

    return package.get("version")


def read_json(path: Path) -> dict | None:
    try:
        return json.loads(path.read_text())
    except (OSError, ValueError):
        return None


class Plugin:
    async def _main(self):
        self.settings = {"launcher": None, "dataDir": None, "shortcuts": {}, **(read_json(SETTINGS) or {})}
        self.listing = self._with_artwork(read_json(LISTING))
        self.refreshing = asyncio.Lock()
        self.installer = Installer(INSTALLS, self._install_paths, self._installs_changed, self._install_finished)
        self.videos = None
        self.metascores: asyncio.Task | None = None

        try:
            from lancommander.videos import VideoServer

            self.videos = VideoServer()
            await self.videos.start()
        except Exception as error:  # Without it the videos can't be played, and nothing else is missing
            decky.logger.error("Could not start the video server: %s", error)
            self.videos = None

        self._write_run_script()
        self.prompt_watcher = asyncio.create_task(self._watch_save_prompts())

    async def _unload(self):
        self.prompt_watcher.cancel()

        if self.metascores:
            self.metascores.cancel()

        await self.installer.stop()

        if self.videos:
            await self.videos.stop()

    def _paths(self) -> tuple[Path | None, Path | None]:
        """The launcher and its data directory, as chosen by the user or else found"""
        chosen_launcher, chosen_data_dir = self.settings["launcher"], self.settings["dataDir"]

        found_launcher = Path(chosen_launcher) if chosen_launcher else launcher.find_launcher(HOME)
        data_dir = Path(chosen_data_dir) if chosen_data_dir else launcher.find_data_dir(found_launcher, HOME)

        return found_launcher, data_dir

    def _install_paths(self) -> tuple[Path | None, Path, Path | None]:
        found_launcher, data_dir = self._paths()

        return found_launcher, HOME, data_dir

    async def _installs_changed(self, state: dict) -> None:
        await decky.emit("installs", state)

    async def _install_finished(self, item: dict, installed: bool, error: str | None) -> None:
        if error:
            decky.logger.error("Could not install %s: %s", item["title"], error)

        await decky.emit("install_finished", item, installed, error)

    def _write_run_script(self) -> None:
        found_launcher, data_dir = self._paths()

        if found_launcher and data_dir:
            launcher.write_run_script(RUN_SCRIPT, CHOICES, found_launcher, data_dir, SAVE_PROMPTS)

    async def _watch_save_prompts(self) -> None:
        """Passes on each question which save to use, as the launcher asks it when a game starts"""
        SAVE_PROMPTS.mkdir(parents=True, exist_ok=True)
        passed_on: set[str] = set()

        while True:
            try:
                prompts = await asyncio.to_thread(launcher.save_prompts, SAVE_PROMPTS)
                waiting = {prompt["gameId"] for prompt in prompts}

                for prompt in prompts:
                    if prompt["gameId"] not in passed_on:
                        await decky.emit("save_prompt", prompt)

                passed_on = waiting
            except Exception as error:  # The watch goes on
                decky.logger.error("Could not read the save questions: %s", error)

            await asyncio.sleep(0.5)

    def _save_settings(self) -> None:
        SETTINGS.parent.mkdir(parents=True, exist_ok=True)

        temporary = SETTINGS.with_suffix(".tmp")
        temporary.write_text(json.dumps(self.settings, indent=2))
        temporary.replace(SETTINGS)

    def _game(self, game_id: str) -> dict | None:
        return next((g for g in (self.listing or {}).get("games", []) if g["id"] == game_id), None)

    def _with_artwork(self, listing: dict | None) -> dict | None:
        """
        The listing with the images the server has for games outside the launcher's library, which the list
        only has the cover of, and the size of each game on disk, from their details as last fetched
        """
        for game in (listing or {}).get("games", []):
            details = read_json(DETAILS / f"{game['id']}.json") or {}

            for kind in images.KINDS:
                if not game.get(kind) and details.get(kind):
                    game[kind] = details[kind]

            # For Steam to sort by
            game["installSize"] = details.get("installSize")
            game["releasedOn"] = details.get("releasedOn")
            game["metacritic"] = metacritic.cached(game["title"], METACRITIC / f"{game['id']}.json")[0]

        return listing

    async def _fetch_missing_details(self, found_launcher: Path, data_dir: Path) -> None:
        """Fetches the details of games without them, for their images and sizes, a few at a time"""
        missing = [
            game["id"]
            for game in (self.listing or {}).get("games", [])
            # Details fetched before the launcher gave images and sizes have no place for them
            if "installSize" not in (read_json(DETAILS / f"{game['id']}.json") or {})
        ]
        limit = asyncio.Semaphore(DETAILS_AT_ONCE)

        async def fetch(game_id: str) -> None:
            async with limit:
                try:
                    await launcher.game_details(found_launcher, HOME, data_dir, game_id, DETAILS / f"{game_id}.json")
                except launcher.LauncherError as error:
                    decky.logger.error("%s", error)

        await asyncio.gather(*(fetch(game_id) for game_id in missing))

    async def _look_up_metascores(self) -> None:
        """
        Looks up the Metascores of the games that haven't had theirs looked up lately, one at a time, so Steam
        can sort by them. Each found is sent to the frontend as it's found.
        """
        for game in list((self.listing or {}).get("games", [])):
            path = METACRITIC / f"{game['id']}.json"

            if metacritic.cached(game["title"], path)[1]:
                continue

            try:
                found = await asyncio.to_thread(metacritic.score, game["title"], path)
            except Exception as error:  # One game's lookup going wrong doesn't stop the others
                decky.logger.error("Could not look up the Metascore of %s: %s", game["title"], error)
                continue

            if found:
                game["metacritic"] = found
                await decky.emit("metascore", game["id"], found)

    def _free_space(self, directory: str) -> int | None:
        try:
            # Decky's Python may lack shutil, as it lacks shlex
            usage = os.statvfs(directory) if Path(directory).is_dir() else None
            return usage.f_bavail * usage.f_frsize if usage else None
        except OSError:
            return None

    def _media(self, game_id: str, kind: str) -> dict | None:
        game = self._game(game_id)

        return game.get(kind) if game and kind in images.KINDS else None

    # Called by the frontend

    async def get_settings(self) -> dict:
        found_launcher, data_dir = self._paths()

        return {
            "launcher": str(found_launcher) if found_launcher else None,
            "dataDir": str(data_dir) if data_dir else None,
            "home": str(HOME),
            "runScript": str(RUN_SCRIPT),
            "version": plugin_version(),
        }

    async def set_path(self, name: str, path: str | None) -> dict:
        if name in ("launcher", "dataDir"):
            self.settings[name] = path
            self._save_settings()
            self._write_run_script()

        return await self.get_settings()

    async def get_games(self) -> dict | None:
        """The games as last listed, without waiting for the launcher"""
        return self.listing

    async def refresh_games(self) -> dict:
        async with self.refreshing:
            found_launcher, data_dir = self._paths()

            if not found_launcher:
                return {"error": "The LANCommander launcher wasn't found. Choose it in the plugin's settings."}

            if not data_dir:
                return {"error": "The launcher's data folder wasn't found. Start the launcher and sign in, or choose the folder in the plugin's settings."}

            try:
                self.listing = await launcher.list_games(found_launcher, HOME, data_dir, LISTING)
            except launcher.LauncherError as error:
                decky.logger.error("%s", error)
                return {"error": str(error)}

            await self._fetch_missing_details(found_launcher, data_dir)
            self.listing = self._with_artwork(self.listing)

            if not self.metascores or self.metascores.done():
                self.metascores = asyncio.create_task(self._look_up_metascores())

            self._write_run_script()

            return {"listing": self.listing}

    async def get_thumbnail(self, game_id: str) -> dict | None:
        media = self._media(game_id, "cover")

        return images.encode(await asyncio.to_thread(images.read_thumbnail, media, IMAGES)) if media else None

    async def get_artwork(self, game_id: str, kind: str) -> dict | None:
        media = self._media(game_id, kind)

        return images.encode(await asyncio.to_thread(images.read_artwork, media, IMAGES)) if media else None

    async def get_shortcuts(self) -> dict:
        """The Steam shortcut of each game: its app id, and which images it was given"""
        return self.settings["shortcuts"]

    async def set_shortcut(self, game_id: str, shortcut: dict | None) -> None:
        if shortcut:
            self.settings["shortcuts"][game_id] = shortcut
        else:
            self.settings["shortcuts"].pop(game_id, None)

        self._save_settings()

    async def choose_action(self, game_id: str, action_id: str) -> None:
        """Sets the way to play for the game's next start"""
        # Both end up in a path and on a command line
        game_id, action_id = str(uuid.UUID(game_id)), str(uuid.UUID(action_id))

        CHOICES.mkdir(parents=True, exist_ok=True)
        (CHOICES / game_id).write_text(action_id)

    async def get_install_directories(self) -> list[dict]:
        """The folders set in the launcher, with the space left in each, or none if it isn't there"""
        directories = []

        for directory in (self.listing or {}).get("installDirectories", []):
            directories.append({"path": directory, "free": self._free_space(directory)})

        return directories

    async def get_installs(self) -> dict:
        return self.installer.state()

    async def get_addons(self, game_id: str) -> dict:
        """The mods offered when installing the game, with those for this platform selected"""
        game_id = str(uuid.UUID(game_id))
        found_launcher, data_dir = self._paths()

        if not found_launcher or not data_dir:
            return {"addons": [], "error": "The launcher wasn't found"}

        try:
            return {"addons": await launcher.game_addons(found_launcher, HOME, data_dir, game_id, ADDONS / f"{game_id}.json")}
        except launcher.LauncherError as error:
            decky.logger.error("%s", error)
            return {"addons": [], "error": str(error)}

    async def install_game(self, game_id: str, directory: str, addons: list[str] | None = None) -> None:
        game_id = str(uuid.UUID(game_id))
        game = self._game(game_id)

        if not game:
            raise ValueError("No such game")

        if addons is not None:
            addons = [str(uuid.UUID(addon)) for addon in addons]

        # The download isn't started without room for the game
        needed = (read_json(DETAILS / f"{game_id}.json") or {}).get("installSize")
        free = self._free_space(directory)

        if needed and free is not None and needed > free:
            raise ValueError(f"Not enough space in {directory}")

        await self.installer.add(game_id, game["title"], directory, addons)

    async def cancel_install(self, game_id: str) -> None:
        await self.installer.cancel(str(uuid.UUID(game_id)))

    async def get_details(self, game_id: str, fresh: bool) -> dict:
        """
        A game's description, screenshots and more, as last fetched or else from the launcher. With fresh,
        always from the launcher, falling back on what was fetched before.
        """
        game_id = str(uuid.UUID(game_id))
        path = DETAILS / f"{game_id}.json"
        cached = read_json(path)

        if cached and not fresh:
            return {"details": cached}

        found_launcher, data_dir = self._paths()

        if not found_launcher or not data_dir:
            return {"details": cached, "error": "The launcher wasn't found"}

        try:
            return {"details": await launcher.game_details(found_launcher, HOME, data_dir, game_id, path)}
        except launcher.LauncherError as error:
            decky.logger.error("%s", error)
            return {"details": cached, "error": str(error)}

    async def get_screenshot(self, game_id: str, index: int, large: bool) -> dict | None:
        details = read_json(DETAILS / f"{str(uuid.UUID(game_id))}.json") or {}
        screenshots = details.get("screenshots", [])

        if not 0 <= index < len(screenshots):
            return None

        read = images.read_artwork if large else images.read_thumbnail

        return images.encode(await asyncio.to_thread(read, screenshots[index], IMAGES))

    async def get_saves(self, game_id: str) -> dict:
        """The user's saves of the game on the server, newest first"""
        game_id = str(uuid.UUID(game_id))
        found_launcher, data_dir = self._paths()

        if not found_launcher or not data_dir:
            return {"saves": [], "error": "The launcher wasn't found"}

        try:
            return {"saves": await launcher.game_saves(found_launcher, HOME, data_dir, game_id, SAVES / f"{game_id}.json")}
        except launcher.LauncherError as error:
            decky.logger.error("%s", error)
            return {"saves": [], "error": str(error)}

    async def restore_save(self, game_id: str, save_id: str) -> dict:
        found_launcher, data_dir = self._paths()

        if not found_launcher or not data_dir:
            return {"error": "The launcher wasn't found"}

        try:
            await launcher.restore_save(found_launcher, HOME, data_dir, str(uuid.UUID(game_id)), str(uuid.UUID(save_id)))
            return {}
        except launcher.LauncherError as error:
            decky.logger.error("%s", error)
            return {"error": str(error)}

    async def get_save_prompts(self) -> list[dict]:
        return launcher.save_prompts(SAVE_PROMPTS)

    async def save_prompt_shown(self, game_id: str) -> None:
        launcher.mark_save_prompt_shown(SAVE_PROMPTS, str(uuid.UUID(game_id)))

    async def answer_save_prompt(self, game_id: str, use_server: bool) -> None:
        launcher.answer_save_prompt(SAVE_PROMPTS, str(uuid.UUID(game_id)), bool(use_server))

    async def get_video_url(self, game_id: str, index: int) -> str | None:
        """An address on this computer Steam can play the video from"""
        details = read_json(DETAILS / f"{str(uuid.UUID(game_id))}.json") or {}
        videos = details.get("videos") or []

        if not self.videos or not 0 <= index < len(videos):
            return None

        return self.videos.url_for(videos[index]["streamUrl"])

    async def uninstall_game(self, game_id: str) -> dict:
        game_id = str(uuid.UUID(game_id))
        found_launcher, data_dir = self._paths()

        if not found_launcher or not data_dir:
            return {"error": "The launcher wasn't found"}

        if self.installer.is_busy_with(game_id):
            return {"error": "The game is being installed"}

        try:
            await launcher.uninstall(found_launcher, HOME, data_dir, game_id)
            return {}
        except launcher.LauncherError as error:
            decky.logger.error("%s", error)
            return {"error": str(error)}

    async def get_metacritic(self, game_id: str) -> int | None:
        """The game's Metascore, looked up by its title"""
        game_id = str(uuid.UUID(game_id))
        game = self._game(game_id)

        if not game:
            return None

        return await asyncio.to_thread(metacritic.score, game["title"], METACRITIC / f"{game_id}.json")
