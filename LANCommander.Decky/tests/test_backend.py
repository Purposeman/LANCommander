import asyncio
import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent / "py_modules"))

from lancommander import images, launcher  # noqa: E402
from lancommander.installer import Installer  # noqa: E402

GAME = "11111111-1111-1111-1111-111111111111"
PNG = b"\x89PNG\r\n\x1a\n"


class BackendTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.home = Path(directory.name) / "ho me's"
        self.data = self.home / "Applications/Data"
        self.data.mkdir(parents=True)
        (self.data / launcher.DATABASE).touch()

    def make_launcher(self, name: str, body: str = "", age: int = 0) -> Path:
        path = self.home / "Applications" / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(f"#!/bin/bash\n{body}\n")
        path.chmod(0o755)
        os.utime(path, (1_000_000 - age, 1_000_000 - age))
        return path

    def test_finds_the_newest_launcher_and_its_data(self):
        self.make_launcher("LANCommander.Launcher-Linux.AppImage", age=100)
        newest = self.make_launcher("LANCommander-kaktus/LANCommander.Launcher")

        self.assertEqual(launcher.find_launcher(self.home), newest)
        self.assertEqual(launcher.find_data_dir(newest, self.home), self.data)

    def test_finds_nothing_where_there_is_nothing(self):
        self.assertIsNone(launcher.find_launcher(self.home))
        (self.data / launcher.DATABASE).unlink()
        self.assertIsNone(launcher.find_data_dir(None, self.home))

    def test_run_script_uses_a_choice_once(self):
        target = self.make_launcher("LANCommander.AppImage", 'echo "$LANCOMMANDER_DATA_DIR|$LD_PRELOAD|$*"')
        script, choices = self.home / "run-game.sh", self.home / "choices"
        launcher.write_run_script(script, choices, target, self.data, self.home / "prompts")
        choices.mkdir()
        (choices / GAME).write_text("action")

        def run():
            environment = {**os.environ, "LD_PRELOAD": ""}
            return subprocess.run([script, GAME], env=environment, capture_output=True, text=True, check=True).stdout.strip()

        self.assertEqual(run(), f"{self.data}||Run --GameId {GAME} --ActionId action")
        self.assertEqual(run(), f"{self.data}||Run --GameId {GAME}")
        self.assertIn(f"export LANCOMMANDER_SAVE_PROMPT_DIR='{self.home}/prompts'", script.read_text().replace("'\\''", "'"))

    def list_games(self, body: str, **kwargs) -> dict:
        target = self.make_launcher("LANCommander.AppImage", body)
        return asyncio.run(launcher.list_games(target, self.home, self.data, self.home / "games.json", **kwargs))

    def test_answers_a_save_prompt(self):
        prompts = self.home / "prompts"
        prompts.mkdir()
        (prompts / f"{GAME}.json").write_text(json.dumps({"gameId": GAME}))

        self.assertEqual(launcher.save_prompts(prompts), [{"gameId": GAME}])

        launcher.mark_save_prompt_shown(prompts, GAME)
        launcher.answer_save_prompt(prompts, GAME, True)

        self.assertTrue((prompts / f"{GAME}.shown").is_file())
        self.assertEqual((prompts / f"{GAME}.answer").read_text(), "server")

    def test_a_save_prompt_that_is_gone_is_not_answered(self):
        prompts = self.home / "prompts"
        prompts.mkdir()

        launcher.answer_save_prompt(prompts, GAME, False)

        self.assertEqual(list(prompts.iterdir()), [])

    def test_lists_games(self):
        listing = {"online": True, "games": []}

        self.assertEqual(self.list_games(f"echo '{json.dumps(listing)}' > \"$3\""), listing)
        self.assertEqual(json.loads((self.home / "games.json").read_text()), listing)

    def test_a_failed_list_keeps_the_previous_one(self):
        (self.home / "games.json").write_text("{}")

        for body, message in (("exit 1", "See its log"), ("exit 0", "too old"), ("sleep 5", "too long")):
            with self.subTest(body), self.assertRaisesRegex(launcher.LauncherError, message):
                self.list_games(body, timeout=1)

        self.assertEqual((self.home / "games.json").read_text(), "{}")

    def test_gets_a_games_details(self):
        target = self.make_launcher("LANCommander.AppImage", 'echo "{\\"title\\": \\"$3\\"}" > "$5"')
        output = self.home / "details" / f"{GAME}.json"

        details = asyncio.run(launcher.game_details(target, self.home, self.data, GAME, output))

        self.assertEqual(details, {"title": GAME})
        self.assertEqual(json.loads(output.read_text()), details)

    def test_restores_a_save(self):
        target = self.make_launcher("LANCommander.AppImage", 'echo "$*" > "$HOME/args"; [ "$5" = good ]')

        asyncio.run(launcher.restore_save(target, self.home, self.data, GAME, "good"))
        self.assertEqual((self.home / "args").read_text().strip(), f"RestoreSave --GameId {GAME} --SaveId good")

        with self.assertRaisesRegex(launcher.LauncherError, "Could not restore the save"):
            asyncio.run(launcher.restore_save(target, self.home, self.data, GAME, "bad"))

    def test_artwork_is_read_from_the_launcher(self):
        path = self.home / "image"
        path.write_bytes(PNG + b"data")

        self.assertEqual(images.read_artwork({"path": str(path)}, self.home), PNG + b"data")
        self.assertEqual(images.encode(PNG)["type"], "png")
        self.assertIsNone(images.encode(b"GIF89a"))
        self.assertIsNone(images.encode(None))



# Writes its progress as the launcher does, then ends as its game id says: "...1" succeeds, "...2" fails,
# "...3" runs until terminated
FAKE_INSTALL = r"""
trap 'echo "{\"status\":\"Failed\"}" > "$7"; exit 1' TERM
echo "$*" >> "$(dirname "$7")/arguments"
echo '{"title":"x","status":"Downloading","bytesDownloaded":5,"totalBytes":10,"transferSpeed":1}' > "$7"
sleep 0.6
case "$3" in
  *1) echo '{"status":"Complete","bytesDownloaded":10,"totalBytes":10,"transferSpeed":0}' > "$7" ;;
  *2) exit 1 ;;
  *3) while true; do sleep 0.1; done ;;
esac
"""


class InstallerTests(unittest.TestCase):
    setUp = BackendTests.setUp
    make_launcher = BackendTests.make_launcher

    def run_installs(self, *games: str, cancel: str | None = None, addons: list[str] | None = None):
        target = self.make_launcher("LANCommander.AppImage", FAKE_INSTALL)
        work = self.home / "installs"
        states, finished = [], []

        async def changed(state):
            states.append(json.loads(json.dumps(state)))

        async def done(item, installed, error):
            finished.append((item["gameId"], installed, error))

        async def run():
            installer = Installer(work, lambda: (target, self.home, self.data), changed, done)

            for game in games:
                await installer.add(game, f"Game {game[-1]}", "/games", addons)

            # Added twice, installed once
            await installer.add(games[0], "Again", "/games")

            if cancel:
                await asyncio.sleep(0.3)
                await installer.cancel(cancel)

            await installer.runner

        asyncio.run(run())

        return states, finished, (work / "arguments").read_text().splitlines()

    def test_installs_one_at_a_time_and_tells_how_each_ended(self):
        ok, failing = GAME[:-1] + "1", GAME[:-1] + "2"

        states, finished, arguments = self.run_installs(ok, failing)

        self.assertEqual(finished, [(ok, True, None), (failing, False, "The install failed. See the launcher's log.")])
        self.assertEqual(arguments[0], f"Install --GameId {ok} --InstallDirectory /games --Progress {self.home}/installs/{ok}.json")
        self.assertEqual(len(arguments), 2)

        downloading = next(s for s in states if s["current"] and s["current"]["status"] == "Downloading")
        self.assertEqual(downloading["current"]["bytesDownloaded"], 5)
        self.assertEqual([q["gameId"] for q in downloading["queued"]], [failing])
        self.assertEqual(states[-1], {"current": None, "queued": []})

    def test_cancels_the_running_install_and_drops_a_queued_one(self):
        running, queued = GAME[:-1] + "3", GAME[:-1] + "1"

        _, finished, arguments = self.run_installs(running, queued, cancel=running)

        self.assertEqual(finished[0], (running, False, "Canceled"))

        # Cancelling the queued one before its turn
        _, finished, _ = self.run_installs(queued, running, cancel=running)
        self.assertEqual(finished, [(queued, True, None)])

    def test_installs_the_mods_chosen(self):
        ok = GAME[:-1] + "1"

        _, _, arguments = self.run_installs(ok, addons=["a", "b"])
        self.assertTrue(arguments[0].endswith(f"{ok}.json --Addons a,b"))

        (self.home / "installs/arguments").unlink()
        _, _, arguments = self.run_installs(ok, addons=[])
        self.assertTrue(arguments[0].endswith("--Addons none"))

    def test_lists_a_games_mods(self):
        target = self.make_launcher("LANCommander.AppImage", 'echo "[{\\"id\\": \\"$3\\"}]" > "$5"')

        addons = asyncio.run(launcher.game_addons(target, self.home, self.data, GAME, self.home / "addons.json"))

        self.assertEqual(addons, [{"id": GAME}])


if __name__ == "__main__":
    unittest.main()
