import asyncio
import json
import uuid
from pathlib import Path

import decky

from lancommander import images, launcher

HOME = Path(decky.DECKY_USER_HOME)
SETTINGS = Path(decky.DECKY_PLUGIN_SETTINGS_DIR) / "settings.json"
RUNTIME = Path(decky.DECKY_PLUGIN_RUNTIME_DIR)
LISTING = RUNTIME / "games.json"
IMAGES = RUNTIME / "images"
CHOICES = RUNTIME / "choices"
RUN_SCRIPT = RUNTIME / "run-game.sh"


def read_json(path: Path) -> dict | None:
    try:
        return json.loads(path.read_text())
    except (OSError, ValueError):
        return None


class Plugin:
    async def _main(self):
        self.settings = {"launcher": None, "dataDir": None, "shortcuts": {}, **(read_json(SETTINGS) or {})}
        self.listing = read_json(LISTING)
        self.refreshing = asyncio.Lock()

        self._write_run_script()

    def _paths(self) -> tuple[Path | None, Path | None]:
        """The launcher and its data directory, as chosen by the user or else found"""
        chosen_launcher, chosen_data_dir = self.settings["launcher"], self.settings["dataDir"]

        found_launcher = Path(chosen_launcher) if chosen_launcher else launcher.find_launcher(HOME)
        data_dir = Path(chosen_data_dir) if chosen_data_dir else launcher.find_data_dir(found_launcher, HOME)

        return found_launcher, data_dir

    def _write_run_script(self) -> None:
        found_launcher, data_dir = self._paths()

        if found_launcher and data_dir:
            launcher.write_run_script(RUN_SCRIPT, CHOICES, found_launcher, data_dir)

    def _save_settings(self) -> None:
        SETTINGS.parent.mkdir(parents=True, exist_ok=True)

        temporary = SETTINGS.with_suffix(".tmp")
        temporary.write_text(json.dumps(self.settings, indent=2))
        temporary.replace(SETTINGS)

    def _media(self, game_id: str, kind: str) -> dict | None:
        game = next((g for g in (self.listing or {}).get("games", []) if g["id"] == game_id), None)

        return game.get(kind) if game and kind in images.KINDS else None

    # Called by the frontend

    async def get_settings(self) -> dict:
        found_launcher, data_dir = self._paths()

        return {
            "launcher": str(found_launcher) if found_launcher else None,
            "dataDir": str(data_dir) if data_dir else None,
            "home": str(HOME),
            "runScript": str(RUN_SCRIPT),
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
