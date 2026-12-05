"""
Passes videos from the LANCommander server on to Steam. Steam's pages are served over HTTPS, so a video from
the server over plain HTTP is blocked as mixed content, but one from this computer's own address isn't.
"""

import secrets

from aiohttp import ClientSession, ClientTimeout, web

# What a request may pass on, so the video can be sought in
FORWARDED_REQUEST_HEADERS = ("Range", "If-Range")
FORWARDED_RESPONSE_HEADERS = ("Content-Type", "Content-Length", "Content-Range", "Accept-Ranges", "Last-Modified", "ETag")


class VideoServer:
    def __init__(self):
        self.runner: web.AppRunner | None = None
        self.session: ClientSession | None = None
        self.port = 0
        # Only the videos handed out can be fetched, by a token that can't be guessed
        self.urls: dict[str, str] = {}

    async def start(self) -> None:
        app = web.Application()
        app.router.add_get("/video/{token}", self._serve)

        self.session = ClientSession(timeout=ClientTimeout(total=None, sock_connect=10))
        self.runner = web.AppRunner(app)
        await self.runner.setup()

        site = web.TCPSite(self.runner, "127.0.0.1", 0)
        await site.start()

        self.port = site._server.sockets[0].getsockname()[1]

    async def stop(self) -> None:
        if self.runner:
            await self.runner.cleanup()
        if self.session:
            await self.session.close()

    def url_for(self, url: str) -> str:
        token = next((t for t, u in self.urls.items() if u == url), None) or secrets.token_urlsafe(16)
        self.urls[token] = url

        return f"http://127.0.0.1:{self.port}/video/{token}"

    async def _serve(self, request: web.Request) -> web.StreamResponse:
        url = self.urls.get(request.match_info["token"])

        if not url or not self.session:
            raise web.HTTPNotFound()

        headers = {name: request.headers[name] for name in FORWARDED_REQUEST_HEADERS if name in request.headers}

        async with self.session.get(url, headers=headers) as upstream:
            response = web.StreamResponse(
                status=upstream.status,
                headers={name: upstream.headers[name] for name in FORWARDED_RESPONSE_HEADERS if name in upstream.headers},
            )
            await response.prepare(request)

            try:
                async for chunk in upstream.content.iter_chunked(64 * 1024):
                    await response.write(chunk)
            except ConnectionResetError:
                # Steam stopped reading, as when the video is sought in or closed
                pass

            return response
