"""Reads game images from the launcher's media folder, or the server when they aren't there."""

import base64
import hashlib
import urllib.request
from pathlib import Path

KINDS = ("cover", "background", "logo", "grid")

# Some logos and backgrounds are over 10 MB, far more than Steam shows
MAX_FILE_SIZE = 3 * 1024 * 1024
LARGE_WIDTH = 1920


def image_type(data: bytes) -> str | None:
    """The type by the name Steam uses for it, or None if Steam can't use it"""
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        return "png"
    if data.startswith(b"\xff\xd8\xff"):
        return "jpg"

    return None


def _download(url: str, cache: Path) -> bytes:
    path = cache / hashlib.sha256(url.encode()).hexdigest()

    if path.is_file():
        return path.read_bytes()

    with urllib.request.urlopen(url, timeout=15) as response:
        data = response.read()

    cache.mkdir(parents=True, exist_ok=True)

    temporary = path.with_suffix(".tmp")
    temporary.write_bytes(data)
    temporary.replace(path)

    return data


def _cache_key(media: dict, query: str = "") -> str:
    # The server ignores the checksum; it's there so a changed image gets a new place in the cache
    return f"{media['thumbnailUrl']}?{query}crc={media.get('crc32') or ''}"


def read_thumbnail(media: dict, cache: Path) -> bytes | None:
    """A small image for the library tab"""
    if media.get("thumbnailUrl"):
        try:
            return _download(_cache_key(media), cache)
        except OSError:
            pass

    return _read_local(media)


def read_artwork(media: dict, cache: Path) -> bytes | None:
    """An image for a Steam shortcut, at full size unless it's needlessly large"""
    data = _read_local(media, MAX_FILE_SIZE)

    if data and image_type(data):
        return data

    if media.get("thumbnailUrl"):
        try:
            return _download(_cache_key(media, f"width={LARGE_WIDTH}&"), cache)
        except OSError:
            pass

    return _read_local(media)


def _read_local(media: dict, max_size: int | None = None) -> bytes | None:
    if not media.get("path"):
        return None

    path = Path(media["path"])

    try:
        if max_size is not None and path.stat().st_size > max_size:
            return None

        return path.read_bytes()
    except OSError:
        return None


def encode(data: bytes | None) -> dict | None:
    """The image as the frontend takes it, or None if Steam can't use it"""
    kind = image_type(data) if data else None

    return {"type": kind, "data": base64.b64encode(data).decode()} if kind else None
