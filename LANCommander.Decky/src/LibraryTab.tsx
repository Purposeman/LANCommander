import { Focusable, Navigation, SteamSpinner } from "@decky/ui";
import { toaster } from "@decky/api";
import { useEffect, useRef, useState } from "react";
import { FaCheck } from "react-icons/fa";
import { Game, getThumbnail } from "./backend";
import { getShortcutAppId } from "./shortcuts";
import { refresh, useStore } from "./store";

// By image, so a changed cover is read again
const thumbnails = new Map<string, Promise<string | null>>();

function loadThumbnail(game: Game): Promise<string | null> {
  const key = `${game.cover?.id}-${game.cover?.crc32}`;
  let thumbnail = thumbnails.get(key);

  if (!thumbnail) {
    thumbnail = getThumbnail(game.id).then(
      (image) => image && `data:image/${image.type === "jpg" ? "jpeg" : "png"};base64,${image.data}`,
      () => null,
    );
    thumbnails.set(key, thumbnail);
  }

  return thumbnail;
}

function Cover({ game }: { game: Game }) {
  const [source, setSource] = useState<string | null>(null);
  const element = useRef<HTMLDivElement>(null);

  // Read once it's about to be seen, as there can be hundreds
  useEffect(() => {
    if (!game.cover || !element.current) return;

    let current = true;

    // The library is in a window of its own, which is the one to watch
    const view = (element.current.ownerDocument.defaultView ?? window) as typeof window;
    const observer = new view.IntersectionObserver(
      (entries) => {
        if (!entries.some((entry) => entry.isIntersecting)) return;

        observer.disconnect();
        loadThumbnail(game).then((loaded) => current && setSource(loaded));
      },
      { rootMargin: "600px" },
    );

    observer.observe(element.current);

    return () => {
      current = false;
      observer.disconnect();
    };
  }, [game.cover?.id, game.cover?.crc32]);

  return (
    <div
      ref={element}
      style={{
        position: "relative",
        aspectRatio: "2 / 3",
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        background: "#23262e",
        overflow: "hidden",
      }}
    >
      {source ? (
        <img
          src={source}
          alt={game.title}
          style={{ width: "100%", height: "100%", objectFit: "cover", opacity: game.installed ? 1 : 0.6 }}
        />
      ) : (
        <div style={{ padding: "0.5em", textAlign: "center" }}>{game.title}</div>
      )}
      {game.installed && (
        <div
          style={{
            position: "absolute",
            top: 8,
            right: 8,
            width: 24,
            height: 24,
            borderRadius: "50%",
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            background: "#59bf40",
            color: "white",
          }}
        >
          <FaCheck size={12} />
        </div>
      )}
    </div>
  );
}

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
          <Focusable
            key={game.id}
            onActivate={() => open(game)}
            onOKActionDescription={game.installed ? "Open" : "Not Installed"}
            onSecondaryButton={() => refresh(true)}
            onSecondaryActionDescription="Refresh"
          >
            <Cover game={game} />
          </Focusable>
        ))}
      </Focusable>
    </div>
  );
}

export function GameCount() {
  const { listing } = useStore();

  return <span style={{ marginLeft: "0.5em", opacity: 0.6 }}>{listing?.games.length ?? ""}</span>;
}
