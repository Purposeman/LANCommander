import { findClassModule, Focusable, FooterLegendProps } from "@decky/ui";
import { useEffect, useRef, useState } from "react";
import { Game, getThumbnail } from "./backend";
import { installOf, useInstalls } from "./installs";

// Steam's own classes, so the games look like the rest of the library and CSS Loader's themes apply
const tile = findClassModule((m) => m.LibraryItemBox && m.AppPortraitBanner);
const image = findClassModule((m) => m.GreyBackground && m.CustomImage && m.PortraitImage);

const classes = (...names: (string | undefined)[]) => names.filter(Boolean).join(" ");

const svg = (content: string) =>
  `url("data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 20">${content}</svg>`)}")`;

const DOWNLOAD_ICON = svg('<path fill="#fff" d="M9 3h2v6l2-2 1.4 1.4L10 12.8 5.6 8.4 7 7l2 2zM4 12h2v3h8v-3h2v5H4z"/>');
const CHECK_ICON = svg('<path fill="none" stroke="#fff" stroke-width="2.5" d="M4.5 10.5l3.5 3.5 7.5-8"/>');

/**
 * Like games in Steam: those not installed have a download icon, and installed ones a check mark while in
 * focus. The variables are those of the CSS Loader theme "Uninstalled Game Icon", whose settings are used
 * if it's there.
 */
export const TILE_STYLE = `
.lancommander-badge {
  position: absolute;
  z-index: 3;
  right: 4px;
  bottom: 4px;
  box-sizing: border-box;
  width: 24px;
  height: 24px;
  padding: 2px;
  border-radius: 50%;
  background: center / contain no-repeat content-box;
  pointer-events: none;
}
.lancommander-not-installed {
  background-image: var(--install-icon, ${DOWNLOAD_ICON});
  background-color: rgba(0, 0, 0, var(--opacity, 0.7));
  backdrop-filter: blur(calc(100px * var(--blur, 1)));
  border: calc(1px * var(--outline, 0)) solid;
  opacity: var(--unfocus, 1);
}
.gpfocus > .lancommander-not-installed {
  opacity: var(--focus, 1);
}
.lancommander-installed {
  background-image: ${CHECK_ICON};
  background-color: #1a9fff;
  opacity: 0;
  transition: opacity 0.3s;
}
.gpfocus > .lancommander-installed,
:hover > .lancommander-installed {
  opacity: 1;
}
.lancommander-progress {
  position: absolute;
  z-index: 3;
  left: 6px;
  right: 6px;
  bottom: 6px;
  height: 6px;
  border-radius: 3px;
  overflow: hidden;
  background: rgba(0, 0, 0, 0.7);
  pointer-events: none;
}
.lancommander-progress > div {
  height: 100%;
  background: #1a9fff;
  transition: width 0.5s;
}
`;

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
      className={classes(image?.Container, image?.PortraitImage, image?.GreyBackground)}
      style={{ display: "block", position: "relative", width: "100%", boxSizing: "border-box", paddingTop: "150%" }}
    >
      {source ? (
        <img
          src={source}
          alt={game.title}
          className={image?.Image}
          style={{ position: "absolute", inset: 0, width: "100%", height: "100%", objectFit: "cover" }}
        />
      ) : (
        <div
          style={{
            position: "absolute",
            inset: 0,
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            padding: "0.5em",
            textAlign: "center",
            overflow: "hidden",
          }}
        >
          {game.title}
        </div>
      )}
    </div>
  );
}

export function Tile({ game, ...actions }: { game: Game; onActivate: () => void } & FooterLegendProps) {
  const install = installOf(useInstalls(), game.id);

  return (
    <div className={classes(tile?.Draggable, tile?.HoversEnabled)}>
      <Focusable
        {...actions}
        noFocusRing={!!tile}
        role="link"
        className={classes(tile?.LibraryItemBox, tile?.Portrait, tile?.BasicMode)}
        style={{ position: "relative" }}
      >
        <Cover game={game} />
        {install ? (
          // Empty while the game waits its turn
          <div className="lancommander-progress">
            <div style={{ width: `${Math.round((install.progress ?? 0) * 100)}%` }} />
          </div>
        ) : (
          <div className={`lancommander-badge lancommander-${game.installed ? "installed" : "not-installed"}`} />
        )}
      </Focusable>
    </div>
  );
}
