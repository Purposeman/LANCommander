import json
import sys
import tempfile
import time
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent / "py_modules"))

from lancommander import metacritic  # noqa: E402


def page(title: str, score: int | None) -> dict:
    return {"components": [{"data": {"item": {"title": title, "criticScoreSummary": {"score": score}}}}]}


class MetacriticTests(unittest.TestCase):
    def test_names_pages_as_metacritic_does(self):
        self.assertEqual(metacritic.slugify("SteamWorld Dig 2"), "steamworld-dig-2")
        self.assertEqual(metacritic.slugify("Assassin's Creed: Director's Cut"), "assassins-creed-directors-cut")
        self.assertEqual(metacritic.slugify("Banjo-Kazooie"), "banjo-kazooie")
        self.assertEqual(metacritic.slugify("Ratchet & Clank"), "ratchet-and-clank")

    def test_tries_the_title_without_its_subtitle(self):
        self.assertEqual(metacritic.candidates("XIII - Classic"), ["xiii-classic", "xiii"])
        self.assertEqual(metacritic.candidates("XIII"), ["xiii"])

    def test_takes_the_score_of_the_same_game_only(self):
        self.assertEqual(metacritic.parse(page("SteamWorld Dig", 82), "SteamWorld Dig"), 82)
        self.assertEqual(metacritic.parse(page("XIII", 74), "XIII - Classic"), 74)
        self.assertIsNone(metacritic.parse(page("SteamWorld Dig 2", 88), "SteamWorld Dig"))
        self.assertIsNone(metacritic.parse(page("Unscored", None), "Unscored"))
        self.assertIsNone(metacritic.parse({}, "Anything"))

    def test_knows_when_a_score_was_looked_up_too_long_ago(self):
        with tempfile.TemporaryDirectory() as directory:
            cache = Path(directory) / "game.json"
            self.assertEqual(metacritic.cached("Dredge", cache), (None, False))

            cache.write_text(json.dumps({"title": "Dredge", "score": 80, "fetched": time.time()}))
            self.assertEqual(metacritic.cached("Dredge", cache), (80, True))
            self.assertEqual(metacritic.cached("Renamed", cache), (None, False))

            cache.write_text(json.dumps({"title": "Dredge", "score": 80, "fetched": time.time() - metacritic.FOUND_FOR - 1}))
            self.assertEqual(metacritic.cached("Dredge", cache), (80, False))

            cache.write_text(json.dumps({"title": "Dredge", "score": None, "fetched": time.time() - metacritic.NOT_FOUND_FOR - 1}))
            self.assertEqual(metacritic.cached("Dredge", cache), (None, False))


if __name__ == "__main__":
    unittest.main()
