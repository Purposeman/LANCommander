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
        launcher.write_run_script(script, choices, target, self.data)
        choices.mkdir()
        (choices / GAME).write_text("action")

        def run():
            environment = {**os.environ, "LD_PRELOAD": ""}
            return subprocess.run([script, GAME], env=environment, capture_output=True, text=True, check=True).stdout.strip()

        self.assertEqual(run(), f"{self.data}||Run --GameId {GAME} --ActionId action")
        self.assertEqual(run(), f"{self.data}||Run --GameId {GAME}")

    def list_games(self, body: str, **kwargs) -> dict:
        target = self.make_launcher("LANCommander.AppImage", body)
        return asyncio.run(launcher.list_games(target, self.home, self.data, self.home / "games.json", **kwargs))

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

    def test_artwork_is_read_from_the_launcher(self):
        path = self.home / "image"
        path.write_bytes(PNG + b"data")

        self.assertEqual(images.read_artwork({"path": str(path)}, self.home), PNG + b"data")
        self.assertEqual(images.encode(PNG)["type"], "png")
        self.assertIsNone(images.encode(b"GIF89a"))
        self.assertIsNone(images.encode(None))


if __name__ == "__main__":
    unittest.main()
