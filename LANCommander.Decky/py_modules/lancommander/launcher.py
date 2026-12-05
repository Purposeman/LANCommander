"""Finds the LANCommander launcher and runs its commands."""

import asyncio
import json
import os
from pathlib import Path

DATABASE = "LANCommander.db"

# Set by Decky (PyInstaller) and Steam for their own libraries, which other programs can't use
FOREIGN_VARIABLES = ("LD_LIBRARY_PATH", "LD_PRELOAD")

RUN_SCRIPT = """#!/bin/bash
# Written by the LANCommander Decky plugin. Starts the game whose id is given.

# Steam's own libraries, which the launcher can't use
unset {foreign}

export LANCOMMANDER_DATA_DIR={data_dir}

# Where the launcher asks which save to use, for the plugin to show
export LANCOMMANDER_SAVE_PROMPT_DIR={prompts}

arguments=(Run --GameId "$1")

# The way to play that was chosen in the plugin, for this start only
choice={choices}/"$1"

if [ -f "$choice" ]; then
    arguments+=(--ActionId "$(cat "$choice")")
    rm -f "$choice"
fi

exec {launcher} "${{arguments[@]}}"
"""


class LauncherError(Exception):
    """A message for the user"""


def quote(text: str) -> str:
    """For the shell. Decky's Python doesn't come with shlex."""
    return "'" + text.replace("'", "'\\''") + "'"


def find_launcher(home: Path) -> Path | None:
    """The most recently installed launcher in ~/Applications, as an AppImage or a folder"""
    applications = home / "Applications"
    candidates = [
        *applications.glob("LANCommander*.AppImage"),
        *applications.glob("LANCommander*/LANCommander.Launcher"),
    ]
    candidates = [c for c in candidates if c.is_file() and os.access(c, os.X_OK)]

    return max(candidates, key=lambda c: c.stat().st_mtime, default=None)


def find_data_dir(launcher: Path | None, home: Path) -> Path | None:
    """
    The launcher keeps its data in "Data" under the directory it's started from, usually its own or
    the one above, or else under ~/.local/share.
    """
    candidates = []

    if launcher:
        candidates += [launcher.parent / "Data", launcher.parent.parent / "Data"]

    candidates += [home / "Data", *sorted((home / ".local/share").glob("LANCommander*/**/Data"))]

    return next((c for c in candidates if (c / DATABASE).is_file()), None)


def clean_environment(environment: dict[str, str], home: Path, data_dir: Path) -> dict[str, str]:
    result = {k: v for k, v in environment.items() if k not in FOREIGN_VARIABLES}
    result["HOME"] = str(home)
    result["LANCOMMANDER_DATA_DIR"] = str(data_dir)

    return result


def write_run_script(path: Path, choices: Path, launcher: Path, data_dir: Path, prompts: Path) -> None:
    """
    The script the Steam shortcuts start. It stays at the same path when the launcher is moved or
    updated, so the shortcuts never change.
    """
    path.parent.mkdir(parents=True, exist_ok=True)

    temporary = path.with_suffix(".tmp")
    temporary.write_text(
        RUN_SCRIPT.format(
            foreign=" ".join(FOREIGN_VARIABLES),
            data_dir=quote(str(data_dir)),
            choices=quote(str(choices)),
            prompts=quote(str(prompts)),
            launcher=quote(str(launcher)),
        )
    )
    temporary.chmod(0o755)
    temporary.replace(path)


async def _write_json(launcher: Path, home: Path, data_dir: Path, arguments: list[str], output: Path, timeout: float, what: str) -> dict:
    """Runs a launcher command that writes JSON to the path given after --Output, and returns what it wrote"""
    output.parent.mkdir(parents=True, exist_ok=True)

    fresh = output.with_suffix(".new")
    fresh.unlink(missing_ok=True)

    try:
        process = await asyncio.create_subprocess_exec(
            str(launcher), *arguments, "--Output", str(fresh),
            env=clean_environment(dict(os.environ), home, data_dir),
            cwd=data_dir.parent,
            stdin=asyncio.subprocess.DEVNULL,
            stdout=asyncio.subprocess.DEVNULL,
            stderr=asyncio.subprocess.DEVNULL,
        )
    except OSError as error:
        raise LauncherError(f"Could not start the launcher: {error.strerror}") from error

    try:
        code = await asyncio.wait_for(process.wait(), timeout)
    except asyncio.TimeoutError:
        process.kill()
        await process.wait()
        raise LauncherError(f"The launcher took too long to {what}") from None

    # A launcher without the command exits normally, having written nothing
    if not fresh.is_file():
        raise LauncherError(
            f"The launcher could not {what}. See its log."
            if code
            else f"This launcher is too old for the plugin. Install one with the {arguments[0]} command."
        )

    result = json.loads(fresh.read_text())
    fresh.replace(output)

    return result


async def list_games(launcher: Path, home: Path, data_dir: Path, output: Path, timeout: float = 120) -> dict:
    """Runs the launcher's List command and returns what it wrote"""
    return await _write_json(launcher, home, data_dir, ["List"], output, timeout, "list the games")


def save_prompts(directory: Path) -> list[dict]:
    """The questions which save to use that the launcher is waiting for answers to"""
    prompts = []

    for path in sorted(directory.glob("*.json")):
        try:
            prompts.append(json.loads(path.read_text()))
        except (OSError, ValueError):  # Answered and removed meanwhile
            continue

    return prompts


def mark_save_prompt_shown(directory: Path, game_id: str) -> None:
    """Tells the launcher the question is shown, so it waits for the answer"""
    if (directory / f"{game_id}.json").is_file():
        (directory / f"{game_id}.shown").touch()


def answer_save_prompt(directory: Path, game_id: str, use_server: bool) -> None:
    if (directory / f"{game_id}.json").is_file():
        temporary = directory / f"{game_id}.answer.tmp"
        temporary.write_text("server" if use_server else "local")
        temporary.replace(directory / f"{game_id}.answer")


async def game_details(launcher: Path, home: Path, data_dir: Path, game_id: str, output: Path, timeout: float = 60) -> dict:
    """Runs the launcher's Details command and returns what it wrote"""
    return await _write_json(launcher, home, data_dir, ["Details", "--GameId", game_id], output, timeout, "get the game's details")


async def game_saves(launcher: Path, home: Path, data_dir: Path, game_id: str, output: Path, timeout: float = 60) -> list:
    """Runs the launcher's Saves command and returns what it wrote"""
    return await _write_json(launcher, home, data_dir, ["Saves", "--GameId", game_id], output, timeout, "list the saves")


async def game_addons(launcher: Path, home: Path, data_dir: Path, game_id: str, output: Path, timeout: float = 60) -> list:
    """Runs the launcher's Addons command and returns the mods offered when installing the game"""
    return await _write_json(launcher, home, data_dir, ["Addons", "--GameId", game_id], output, timeout, "list the mods")


async def _run(launcher: Path, home: Path, data_dir: Path, arguments: list[str], timeout: float, what: str) -> None:
    """Runs a launcher command that fails with an exit code"""
    try:
        process = await asyncio.create_subprocess_exec(
            str(launcher), *arguments,
            env=clean_environment(dict(os.environ), home, data_dir),
            cwd=data_dir.parent,
            stdin=asyncio.subprocess.DEVNULL,
            stdout=asyncio.subprocess.DEVNULL,
            stderr=asyncio.subprocess.DEVNULL,
        )
    except OSError as error:
        raise LauncherError(f"Could not start the launcher: {error.strerror}") from error

    try:
        code = await asyncio.wait_for(process.wait(), timeout)
    except asyncio.TimeoutError:
        process.kill()
        await process.wait()
        raise LauncherError(f"The launcher took too long to {what}") from None

    if code:
        raise LauncherError(f"Could not {what}. See the launcher's log.")


async def restore_save(launcher: Path, home: Path, data_dir: Path, game_id: str, save_id: str, timeout: float = 300) -> None:
    """Runs the launcher's RestoreSave command, which backs up the save there before replacing it"""
    await _run(launcher, home, data_dir, ["RestoreSave", "--GameId", game_id, "--SaveId", save_id], timeout, "restore the save")


async def uninstall(launcher: Path, home: Path, data_dir: Path, game_id: str, timeout: float = 600) -> None:
    """Runs the launcher's Uninstall command"""
    await _run(launcher, home, data_dir, ["Uninstall", "--GameId", game_id], timeout, "uninstall the game")
