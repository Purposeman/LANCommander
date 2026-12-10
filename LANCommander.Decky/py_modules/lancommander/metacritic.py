"""Looks up a game's Metascore on Metacritic by its title."""

import json
import re
import ssl
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

PAGE = "https://backend.metacritic.com/composer/metacritic/pages/games/{slug}/web"

# A score is looked up again after this long, and a game that wasn't found after a day
FOUND_FOR = 30 * 24 * 3600
NOT_FOUND_FOR = 24 * 3600


def slugify(title: str) -> str:
    """As Metacritic names its pages: "SteamWorld Dig 2" is steamworld-dig-2"""
    text = unicodedata.normalize("NFKD", title).encode("ascii", "ignore").decode().lower()
    text = text.replace("&", " and ")
    text = re.sub(r"['’.]", "", text)

    return re.sub(r"[^a-z0-9]+", "-", text).strip("-")


def _comparable(title: str) -> str:
    return re.sub(r"[^a-z0-9]", "", slugify(title))


def candidates(title: str) -> list[str]:
    """The whole title first, then without what follows a colon or dash, as in "XIII - Classic" """
    titles = [title, *(re.split(r"\s*(?::|\s[-–—]\s)\s*", title)[:1])]
    slugs: list[str] = []

    for candidate in titles:
        slug = slugify(candidate)

        if slug and slug not in slugs:
            slugs.append(slug)

    return slugs


# Decky's own Python doesn't know where the system keeps its certificates
CERTIFICATES = (
    "/etc/ssl/certs/ca-certificates.crt",
    "/etc/pki/tls/certs/ca-bundle.crt",
    "/etc/ssl/cert.pem",
)


def _ssl_context() -> ssl.SSLContext:
    context = ssl.create_default_context()

    for path in CERTIFICATES:
        if Path(path).is_file():
            context.load_verify_locations(cafile=path)
            break

    return context


class Unreachable(Exception):
    """Metacritic couldn't be asked, so nothing is known"""


def _fetch(slug: str, timeout: float) -> dict | None:
    """The page, or None if there's none by that name"""
    request = urllib.request.Request(PAGE.format(slug=urllib.parse.quote(slug)), headers={"User-Agent": "Mozilla/5.0"})

    try:
        with urllib.request.urlopen(request, timeout=timeout, context=_ssl_context()) as response:
            return json.loads(response.read())
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return None
        raise Unreachable() from error
    except (OSError, ValueError) as error:
        raise Unreachable() from error


def parse(data: dict | None, title: str) -> int | None:
    """The Metascore, if the page is the game's"""
    try:
        item = data["components"][0]["data"]["item"]
    except (KeyError, IndexError, TypeError):
        return None

    names = {_comparable(title), *(_comparable(t) for t in re.split(r"\s*(?::|\s[-–—]\s)\s*", title)[:1])}

    if _comparable(item.get("title") or "") not in names:
        return None

    score = (item.get("criticScoreSummary") or {}).get("score")

    return score if isinstance(score, int) and score > 0 else None


def cached(title: str, cache: Path) -> tuple[int | None, bool]:
    """The score last found for the game, and whether it's fresh enough not to be looked up again"""
    try:
        found = json.loads(cache.read_text())
    except (OSError, ValueError):
        return None, False

    if not isinstance(found, dict) or found.get("title") != title:
        return None, False

    age = time.time() - found.get("fetched", 0)

    return found.get("score"), age < (FOUND_FOR if found.get("score") else NOT_FOUND_FOR)


def score(title: str, cache: Path, timeout: float = 10) -> int | None:
    """The game's Metascore, from the cache while it's fresh"""
    known, fresh = cached(title, cache)

    if fresh:
        return known

    found = None

    try:
        for slug in candidates(title):
            found = parse(_fetch(slug, timeout), title)

            if found:
                break
    except Unreachable:
        # Asked again next time, keeping what was found before
        return known

    cache.parent.mkdir(parents=True, exist_ok=True)
    cache.write_text(json.dumps({"title": title, "score": found, "fetched": time.time()}))

    return found
