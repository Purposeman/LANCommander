"""Installs games one at a time with the launcher's Install command, keeping track of how far each has come."""

import asyncio
import json
import os
import signal
from pathlib import Path
from typing import Awaitable, Callable

from . import launcher

POLL_INTERVAL = 0.5

# What it takes to start the launcher: the launcher, the home directory and the data directory
Paths = Callable[[], tuple[Path | None, Path, Path | None]]


class Installer:
    def __init__(
        self,
        work_dir: Path,
        paths: Paths,
        on_change: Callable[[dict], Awaitable[None]],
        on_finish: Callable[[dict, bool, str | None], Awaitable[None]],
    ):
        """
        on_change is given the state whenever it changes, and on_finish each install as it ends, with whether
        the game was installed and, if not, why.
        """
        self.work_dir = work_dir
        self.paths = paths
        self.on_change = on_change
        self.on_finish = on_finish
        self.queue: list[dict] = []
        self.current: dict | None = None
        self.process: asyncio.subprocess.Process | None = None
        self.canceled = False
        self.runner: asyncio.Task | None = None

    def state(self) -> dict:
        return {"current": self.current, "queued": [dict(item) for item in self.queue]}

    async def add(self, game_id: str, title: str, directory: str, addons: list[str] | None = None) -> None:
        """addons are the ids of the mods to install with the game; without them, those for this platform are"""
        if self._find(game_id):
            return

        item = {"gameId": game_id, "title": title, "directory": directory}

        if addons is not None:
            item["addons"] = list(addons)

        self.queue.append(item)
        await self.on_change(self.state())

        if not self.runner or self.runner.done():
            self.runner = asyncio.create_task(self._run())

    async def cancel(self, game_id: str) -> None:
        if self.current and self.current["gameId"] == game_id:
            self.canceled = True

            # The launcher cancels the install and cleans up before it ends
            if self.process and self.process.returncode is None:
                self.process.send_signal(signal.SIGTERM)
        else:
            self.queue = [item for item in self.queue if item["gameId"] != game_id]
            await self.on_change(self.state())

    async def stop(self) -> None:
        """Cancels everything, as the plugin is unloaded"""
        self.queue.clear()

        if self.current:
            await self.cancel(self.current["gameId"])

        if self.runner:
            await asyncio.gather(self.runner, return_exceptions=True)

    def is_busy_with(self, game_id: str) -> bool:
        return self._find(game_id) is not None

    def _find(self, game_id: str) -> dict | None:
        if self.current and self.current["gameId"] == game_id:
            return self.current

        return next((item for item in self.queue if item["gameId"] == game_id), None)

    async def _run(self) -> None:
        while self.queue:
            item = self.queue.pop(0)
            self.current = {**item, "status": "Starting", "bytesDownloaded": 0, "totalBytes": 0, "transferSpeed": 0}
            self.canceled = False
            await self.on_change(self.state())

            try:
                error = await self._install(item)
            except Exception as exception:  # Whatever goes wrong, the queue goes on
                error = str(exception) or "The install failed"

            self.current, self.process = None, None
            await self.on_change(self.state())
            await self.on_finish(item, error is None, "Canceled" if self.canceled else error)

    async def _install(self, item: dict) -> str | None:
        found_launcher, home, data_dir = self.paths()

        if not found_launcher or not data_dir:
            return "The launcher wasn't found"

        progress = self.work_dir / f"{item['gameId']}.json"
        progress.parent.mkdir(parents=True, exist_ok=True)
        progress.unlink(missing_ok=True)

        arguments = ["Install", "--GameId", item["gameId"], "--InstallDirectory", item["directory"], "--Progress", str(progress)]

        if "addons" in item:
            arguments += ["--Addons", ",".join(item["addons"]) or "none"]

        try:
            self.process = await asyncio.create_subprocess_exec(
                str(found_launcher),
                *arguments,
                env=launcher.clean_environment(dict(os.environ), home, data_dir),
                cwd=data_dir.parent,
                stdin=asyncio.subprocess.DEVNULL,
                stdout=asyncio.subprocess.DEVNULL,
                stderr=asyncio.subprocess.DEVNULL,
            )
        except OSError as error:
            return f"Could not start the launcher: {error.strerror}"

        # Cancelled before the launcher had started
        if self.canceled:
            self.process.send_signal(signal.SIGTERM)

        while True:
            try:
                code = await asyncio.wait_for(self.process.wait(), POLL_INTERVAL)
                break
            except asyncio.TimeoutError:
                await self._read_progress(progress)

        await self._read_progress(progress)
        progress.unlink(missing_ok=True)

        return None if code == 0 else "The install failed. See the launcher's log."

    async def _read_progress(self, path: Path) -> None:
        try:
            progress = json.loads(path.read_text())
        except (OSError, ValueError):
            return

        changed = {key: progress[key] for key in ("status", "bytesDownloaded", "totalBytes", "transferSpeed") if key in progress}

        if self.current and any(self.current.get(key) != value for key, value in changed.items()):
            self.current.update(changed)
            await self.on_change(self.state())
