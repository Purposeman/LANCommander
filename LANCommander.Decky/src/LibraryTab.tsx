import { Focusable, Navigation, SteamSpinner } from "@decky/ui";
import { toaster } from "@decky/api";
import { useEffect } from "react";
import { Game } from "./backend";
import { showInstallDialog } from "./InstallDialog";
import { formatBytes, getInstallState } from "./installs";
import { gameActions, tabActions } from "./menus";
import { getShortcutAppId } from "./shortcuts";
import { refresh, useStore } from "./store";
import { Tile, TILE_STYLE } from "./Tile";
import { applyView, useView } from "./view";

function open(game: Game) {
  const appId = getShortcutAppId(game.id);

  const { current, queued } = getInstallState();

  if (current?.gameId === game.id) {
    const done = current.totalBytes > 0 ? ` ${formatBytes(current.bytesDownloaded)} of ${formatBytes(current.totalBytes)}` : "";

    toaster.toast({ title: game.title, body: `Installing.${done}` });
  } else if (queued.some((item) => item.gameId === game.id)) {
    toaster.toast({ title: game.title, body: "Waiting to be installed" });
  } else if (!game.installed) {
    showInstallDialog(game);
  } else if (appId === undefined) {
    toaster.toast({ title: game.title, body: "Its Steam shortcut isn't ready yet. Try again in a moment." });
  } else {
    Navigation.Navigate(`/library/app/${appId}`);
  }
}

// Steam's own sizes, which it also chooses by the size of the window
const GRID_STYLE = `
.lancommander-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(134px, 1fr));
  gap: 24px 16px;
}
@media (min-width: 1280px) {
  .lancommander-grid { grid-template-columns: repeat(auto-fill, minmax(172px, 1fr)); }
}
@media (max-width: 853px), (max-height: 500px) {
  .lancommander-grid { grid-template-columns: repeat(auto-fill, minmax(110px, 1fr)); }
}
`;

export function LibraryTab() {
  const { listing, error, refreshing } = useStore();
  const view = useView();

  useEffect(() => void refresh(), []);

  if (!listing?.games.length) {
    return (
      <Focusable
        onActivate={() => refresh(true)}
        onOKActionDescription="Refresh"
        style={{ padding: "2em", textAlign: "center" }}
      >
        {refreshing ? <SteamSpinner /> : (error ?? "No games")}
      </Focusable>
    );
  }

  const games = applyView(listing.games, view);
  const hidden = listing.games.length - games.length;

  return (
    <Focusable {...tabActions()} style={{ padding: "16px 2.8vw 80px" }}>
      <style>{TILE_STYLE + GRID_STYLE}</style>
      {(error || !listing.online) && (
        <div style={{ marginBottom: 16, opacity: 0.7 }}>
          {error ?? "Not connected to the server. Showing the games in your library."}
        </div>
      )}
      {hidden > 0 && (
        // With every game hidden there's nothing else to focus, and the filter can't be changed without it
        <Focusable
          onActivate={games.length ? undefined : tabActions().onSecondaryButton}
          style={{ marginBottom: 16, textAlign: "center", opacity: 0.7 }}
        >
          {hidden === 1 ? "1 game is hidden by the filter" : `${hidden} games are hidden by the filter`}
        </Focusable>
      )}
      <Focusable flow-children="grid" className="lancommander-grid">
        {games.map((game) => (
          <Tile key={game.id} game={game} onActivate={() => open(game)} {...gameActions(game)} />
        ))}
      </Focusable>
    </Focusable>
  );
}

export function GameCount() {
  const { listing } = useStore();
  const view = useView();

  return <span style={{ marginLeft: "0.5em", opacity: 0.6 }}>{listing && applyView(listing.games, view).length}</span>;
}
