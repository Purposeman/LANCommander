import { Focusable, Navigation, SteamSpinner } from "@decky/ui";
import { toaster } from "@decky/api";
import { useEffect } from "react";
import { Game } from "./backend";
import { getShortcutAppId } from "./shortcuts";
import { refresh, useStore } from "./store";
import { Tile, TILE_STYLE } from "./Tile";

function open(game: Game) {
  const appId = getShortcutAppId(game.id);

  if (!game.installed) {
    toaster.toast({ title: game.title, body: "Not installed. Install it in the LANCommander launcher." });
  } else if (appId === undefined) {
    toaster.toast({ title: game.title, body: "Its Steam shortcut isn't ready yet. Try again in a moment." });
  } else {
    Navigation.Navigate(`/library/app/${appId}`);
  }
}

export function LibraryTab() {
  const { listing, error, refreshing } = useStore();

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

  return (
    <div style={{ padding: "16px 2.8vw 80px" }}>
      <style>{TILE_STYLE}</style>
      {(error || !listing.online) && (
        <div style={{ marginBottom: 16, opacity: 0.7 }}>
          {error ?? "Not connected to the server. Showing the games in your library."}
        </div>
      )}
      <Focusable
        flow-children="grid"
        style={{ display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(133px, 1fr))", gap: 16 }}
      >
        {listing.games.map((game) => (
          <Tile
            key={game.id}
            game={game}
            onActivate={() => open(game)}
            onOKActionDescription={game.installed ? "Open" : "Not Installed"}
            onSecondaryButton={() => refresh(true)}
            onSecondaryActionDescription="Refresh"
          />
        ))}
      </Focusable>
    </div>
  );
}

export function GameCount() {
  const { listing } = useStore();

  return <span style={{ marginLeft: "0.5em", opacity: 0.6 }}>{listing?.games.length ?? ""}</span>;
}
