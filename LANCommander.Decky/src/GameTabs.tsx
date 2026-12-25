import { ConfirmModal, DialogButton, Focusable, GamepadButton, Navigation, showModal } from "@decky/ui";
import { toaster } from "@decky/api";
import { ReactNode, useEffect, useState } from "react";
import {
  Game,
  GameDetails,
  getDetails,
  getMetacritic,
  getSaves,
  getScreenshot,
  getVideoUrl,
  Image,
  restoreSave,
  SaveInfo,
} from "./backend";
import { COVER_SIZE_MEDIUM, TILE_GAP, TILE_SIZE, useCollectionTile } from "./collectionTile";
import { formatBytes } from "./installs";
import { Markdown } from "./Markdown";
import { localize } from "./steam";

const toSource = (image: Image | null) =>
  image && `data:image/${image.type === "jpg" ? "jpeg" : "png"};base64,${image.data}`;

function useImage(load: () => Promise<Image | null>, key: unknown[]): string | null {
  const [source, setSource] = useState<string | null>(null);

  useEffect(() => {
    let current = true;

    setSource(null);
    load().then((image) => current && setSource(toSource(image)), () => {});

    return () => {
      current = false;
    };
  }, key);

  return source;
}

const ACCENT = "#1a9fff";

const TABS = ["info", "media", "notes", "saves"] as const;
type Tab = (typeof TABS)[number];

const TAB_TITLES: Record<Tab, string> = { info: "Game Info", media: "Media", notes: "Notes", saves: "Saves" };

/** Pills like Tender's, which select their tab when chosen */
function TabBar({ tabs, tab, onSelect }: { tabs: readonly Tab[]; tab: Tab; onSelect: (tab: Tab) => void }) {
  return (
    <Focusable flow-children="horizontal" style={{ display: "flex", justifyContent: "center", gap: "8px" }}>
      {tabs.map((t) => (
        <Focusable
          key={t}
          onActivate={() => onSelect(t)}
          onGamepadFocus={() => onSelect(t)}
          focusClassName="lancommander-pill-focus"
          style={{
            padding: "6px 16px",
            borderRadius: "16px",
            fontSize: "12px",
            fontWeight: "bold",
            letterSpacing: "0.05em",
            textTransform: "uppercase",
            background: t === tab ? "#ffffff26" : "transparent",
            color: t === tab ? "#fff" : "#ffffff99",
          }}
        >
          {TAB_TITLES[t]}
        </Focusable>
      ))}
    </Focusable>
  );
}

// How much of the bottom of the page Steam's footer covers
const FOOTER_HEIGHT = 80;

/**
 * Steam scrolls a focused tile just into the page, where its footer covers the bottom of it. The page is
 * scrolled further once Steam is done.
 */
function scrollClearOfFooter(tile: HTMLElement | null) {
  setTimeout(() => {
    let page = tile?.parentElement ?? null;

    while (page && !["scroll", "auto"].includes(getComputedStyle(page).overflowY)) page = page.parentElement;

    if (!tile || !page) return;

    const hidden = tile.getBoundingClientRect().bottom - (page.getBoundingClientRect().bottom - FOOTER_HEIGHT);

    if (hidden > 0) page.scrollBy({ top: hidden, behavior: "smooth" });
  }, 300);
}

/** The Steam collections the game is in, with Steam's own tiles as its Game Info section has them */
function SteamCollections({ appId }: { appId: number }) {
  const collections: any[] = (window as any).collectionStore?.GetCollectionListForAppID?.(appId) ?? [];
  const Tile = useCollectionTile();

  if (!collections.length) return null;

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "12px" }}>
      <div style={{ display: "flex", alignItems: "center", gap: "12px" }}>
        <div style={{ fontSize: "20px", color: "#fff" }}>
          {localize("#AppDetails_GameInfo_CollectionsHeader", "Found in these collections")}
        </div>
        <div style={{ flex: 1, height: "1px", background: "#ffffff26" }} />
      </div>
      <Focusable flow-children="horizontal" style={{ display: "flex", flexWrap: "wrap", gap: `${TILE_GAP}px` }}>
        {collections.map((collection) =>
          Tile ? (
            // Steam's grid gives the tile its size
            <Tile
              key={collection.id}
              collection={collection}
              eCoverSize={COVER_SIZE_MEDIUM}
              bStartFocused={false}
              bNoFooterFilter
              style={{ width: `${TILE_SIZE}px`, height: `${TILE_SIZE}px` }}
              onGamepadFocus={(event: any) => scrollClearOfFooter(event.currentTarget)}
            />
          ) : (
            <Focusable
              key={collection.id}
              onGamepadFocus={(event: any) => scrollClearOfFooter(event.currentTarget)}
              onActivate={() => Navigation.Navigate(`/library/collection/${encodeURIComponent(collection.id)}`)}
              focusClassName="lancommander-media-focus"
              style={{ padding: "10px 16px", borderRadius: "4px", background: "#ffffff14", minWidth: "140px" }}
            >
              <div style={{ fontWeight: "bold" }}>{collection.displayName}</div>
              <div style={{ fontSize: "0.8em", opacity: 0.6 }}>{collection.visibleApps?.length ?? 0} games</div>
            </Focusable>
          ),
        )}
      </Focusable>
    </div>
  );
}

/** A line like Unifideck's: the label in grey, then the value */
function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div style={{ display: "flex", alignItems: "baseline", gap: "6px" }}>
      <span style={{ color: "#ffffff80", flexShrink: 0 }}>{label}:</span>
      <span>{children}</span>
    </div>
  );
}

/** Coloured as Metacritic colours its scores */
function Metascore({ score }: { score: number }) {
  const colour = score >= 75 ? "#66cc33" : score >= 50 ? "#ffcc33" : "#ff0000";

  return (
    <span
      style={{
        display: "inline-block",
        minWidth: "24px",
        padding: "0 4px",
        borderRadius: "4px",
        background: colour,
        color: score >= 50 && score < 75 ? "#000" : "#fff",
        fontWeight: "bold",
        textAlign: "center",
      }}
    >
      {score}
    </span>
  );
}

function useMetascore(gameId: string): number | null {
  const [score, setScore] = useState<number | null>(null);

  useEffect(() => {
    let current = true;

    setScore(null);
    getMetacritic(gameId).then((found) => current && setScore(found), () => {});

    return () => {
      current = false;
    };
  }, [gameId]);

  return score;
}

/** The description, cut to a few lines until it's chosen, so the details below show without scrolling */
function Description({ text }: { text: string }) {
  const [open, setOpen] = useState(false);
  const paragraphs = text
    .split(/\n+/)
    .map((paragraph) => paragraph.trim())
    .filter(Boolean);

  return (
    <Focusable
      onActivate={() => setOpen((o) => !o)}
      onOKActionDescription={open ? "Show Less" : "Show More"}
      style={{
        lineHeight: 1.5,
        fontSize: "15px",
        ...(open
          ? {}
          : { display: "-webkit-box", WebkitBoxOrient: "vertical", WebkitLineClamp: 7, overflow: "hidden" }),
      }}
    >
      {paragraphs.map((paragraph, index) => (
        <p key={index} style={{ margin: index < paragraphs.length - 1 ? "0 0 8px" : 0 }}>
          {paragraph}
        </p>
      ))}
    </Focusable>
  );
}

/** The details in short lines to the left, the description beside them, and the collections below */
function GameInfoTab({ gameId, appId, details }: { gameId: string; appId: number; details: GameDetails | null }) {
  const metascore = useMetascore(gameId);

  if (!details) return <div style={{ opacity: 0.6 }}>Loading…</div>;

  const released = details.releasedOn && new Date(details.releasedOn);

  const facts: [string, ReactNode][] = [
    ["Developer", details.developers.join(", ")],
    ["Publisher", details.publishers.join(", ")],
    ["Genres", details.genres.join(", ")],
    ["Released", released ? released.toLocaleDateString(undefined, { dateStyle: "medium" }) : null],
    ["Collections", details.collections.join(", ")],
    ["Download size", details.downloadSize ? formatBytes(details.downloadSize) : null],
    ["Metacritic", metascore && <Metascore score={metascore} />],
  ];

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "20px" }}>
      <div style={{ display: "flex", gap: "40px", alignItems: "flex-start" }}>
        <div style={{ flex: "0 0 340px", display: "flex", flexDirection: "column", gap: "2px", fontSize: "15px", lineHeight: 1.5 }}>
          {facts
            .filter(([, value]) => value)
            .map(([label, value]) => (
              <Fact key={label} label={label}>
                {value}
              </Fact>
            ))}
        </div>
        {details.description && (
          <div style={{ flex: 1, minWidth: 0 }}>
            <Description text={details.description} />
          </div>
        )}
      </div>
      <SteamCollections appId={appId} />
    </div>
  );
}

type MediaItem = { kind: "video"; index: number } | { kind: "screenshot"; index: number };

function mediaOf(details: GameDetails): MediaItem[] {
  return [
    // The videos first, then the six screenshots, three in a row
    ...details.videos.map((_, index): MediaItem => ({ kind: "video", index })),
    ...details.screenshots.map((_, index): MediaItem => ({ kind: "screenshot", index })),
  ];
}

function MediaView({ gameId, item, large }: { gameId: string; item: MediaItem; large: boolean }) {
  const screenshot = useImage(
    () => (item.kind === "screenshot" ? getScreenshot(gameId, item.index, large) : Promise.resolve(null)),
    [gameId, item.kind, item.index, large],
  );
  const [videoUrl, setVideoUrl] = useState<string | null>(null);

  useEffect(() => {
    let current = true;

    setVideoUrl(null);
    if (item.kind === "video") getVideoUrl(gameId, item.index).then((url) => current && setVideoUrl(url), () => {});

    return () => {
      current = false;
    };
  }, [gameId, item.kind, item.index]);

  if (item.kind === "video") {
    if (!videoUrl) return null;

    return large ? (
      <video src={videoUrl} autoPlay controls style={{ width: "100%", height: "100%", objectFit: "contain" }} />
    ) : (
      <div style={{ position: "relative", width: "100%", height: "100%" }}>
        <video src={`${videoUrl}#t=5`} preload="metadata" muted style={{ width: "100%", height: "100%", objectFit: "cover" }} />
        <div
          style={{
            position: "absolute",
            inset: 0,
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            fontSize: "40px",
            textShadow: "0 0 8px #000",
          }}
        >
          ▶
        </div>
      </div>
    );
  }

  return screenshot ? (
    <img src={screenshot} style={{ display: "block", width: "100%", height: "100%", objectFit: large ? "contain" : "cover" }} />
  ) : null;
}

/** The whole screen, paged with left and right, closed with B */
function FullscreenViewer({ gameId, items, start, closeModal }: { gameId: string; items: MediaItem[]; start: number; closeModal?: () => void }) {
  const [index, setIndex] = useState(start);
  const step = (by: number) => setIndex((i) => (i + by + items.length) % items.length);

  return (
    <Focusable
      onActivate={() => step(1)}
      onOKActionDescription="Next"
      onCancelButton={() => closeModal?.()}
      onCancelActionDescription={localize("#Button_Close", "Close")}
      onGamepadDirection={(event) => {
        if (event.detail.button === GamepadButton.DIR_LEFT) step(-1);
        else if (event.detail.button === GamepadButton.DIR_RIGHT) step(1);
      }}
      onKeyDown={(event) => {
        if (event.key === "ArrowLeft") step(-1);
        else if (event.key === "ArrowRight") step(1);
        else if (event.key === "Escape") closeModal?.();
      }}
      style={{ position: "fixed", inset: 0, zIndex: 10000, background: "#000", display: "flex", flexDirection: "column" }}
    >
      <div style={{ flex: 1, minHeight: 0 }}>
        <MediaView gameId={gameId} item={items[index]} large />
      </div>
      <div style={{ textAlign: "center", padding: "8px", opacity: 0.7 }}>
        {index + 1} / {items.length}
      </div>
    </Focusable>
  );
}

function MediaTab({ gameId, details }: { gameId: string; details: GameDetails | null }) {
  if (!details) return <div style={{ opacity: 0.6 }}>Loading…</div>;

  const items = mediaOf(details);

  if (!items.length) return <div style={{ opacity: 0.6 }}>No screenshots or videos</div>;

  return (
    <Focusable flow-children="grid" style={{ display: "grid", gridTemplateColumns: "repeat(3, 1fr)", gap: "12px" }}>
      {items.map((item, index) => (
        <Focusable
          key={index}
          onActivate={() => showModal(<FullscreenViewer gameId={gameId} items={items} start={index} />)}
          onGamepadFocus={(event: any) => scrollClearOfFooter(event.currentTarget)}
          focusClassName="lancommander-media-focus"
          style={{ aspectRatio: "16 / 9", borderRadius: "4px", overflow: "hidden", background: "#0004" }}
        >
          <MediaView gameId={gameId} item={item} large={false} />
        </Focusable>
      ))}
    </Focusable>
  );
}

function SavesTab({ game }: { game: Game }) {
  const [saves, setSaves] = useState<SaveInfo[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let current = true;

    getSaves(game.id).then(
      (result) => {
        if (!current) return;
        setSaves(result.saves);
        setError(result.error ?? null);
      },
      () => current && setError("Could not get the saves"),
    );

    return () => {
      current = false;
    };
  }, [game.id]);

  function restore(save: SaveInfo) {
    const date = new Date(save.createdOn).toLocaleString();

    showModal(
      <ConfirmModal
        strTitle="Restore this save?"
        strDescription={`The save from ${date} replaces the one on this device, which is backed up first.`}
        strOKButtonText="Restore"
        onOK={async () => {
          const result = await restoreSave(game.id, save.id);

          toaster.toast({ title: game.title, body: result.error ?? `Restored the save from ${date}` });
        }}
      />,
    );
  }

  if (error && !saves?.length) return <div style={{ opacity: 0.6 }}>{error}</div>;
  if (!saves) return <div style={{ opacity: 0.6 }}>Loading…</div>;
  if (!saves.length) return <div style={{ opacity: 0.6 }}>No saves on the server</div>;

  return (
    <Focusable style={{ display: "flex", flexDirection: "column", gap: "4px" }}>
      {!game.installed && <div style={{ opacity: 0.6, marginBottom: "8px" }}>Install the game to restore a save.</div>}
      {saves.map((save, index) => (
        <DialogButton
          key={save.id}
          disabled={!game.installed}
          onClick={() => restore(save)}
          style={{ display: "flex", justifyContent: "space-between", textAlign: "left" }}
        >
          <span>
            {new Date(save.createdOn).toLocaleString(undefined, { dateStyle: "long", timeStyle: "short" })}
            {index === 0 && <span style={{ marginLeft: "12px", color: ACCENT, fontSize: "0.8em" }}>LATEST</span>}
          </span>
          <span style={{ opacity: 0.6 }}>{formatBytes(save.size)}</span>
        </DialogButton>
      ))}
    </Focusable>
  );
}

const STYLE = `
.lancommander-pill-focus { background: #ffffff40 !important; color: #fff !important; }
.lancommander-media-focus { outline: 2px solid #fff; outline-offset: 2px; }
`;

/** Details fetched by an older launcher, or cached before it was updated, lack the newer lists */
const complete = (details: GameDetails): GameDetails => ({
  ...details,
  developers: details.developers ?? [],
  publishers: details.publishers ?? [],
  genres: details.genres ?? [],
  platforms: details.platforms ?? [],
  collections: details.collections ?? [],
  screenshots: details.screenshots ?? [],
  videos: details.videos ?? [],
});

/** The game's details, as fetched before at once and then brought up to date */
export function useDetails(gameId: string | undefined): GameDetails | null {
  const [details, setDetails] = useState<GameDetails | null>(null);

  useEffect(() => {
    if (!gameId) return;

    let current = true;

    setDetails(null);
    getDetails(gameId, false)
      .then((result) => {
        if (current && result.details) setDetails(complete(result.details));
        return getDetails(gameId, true);
      })
      .then((result) => current && result.details && setDetails(complete(result.details)))
      .catch((e) => console.error("[LANCommander] Could not get the game's details", e));

    return () => {
      current = false;
    };
  }, [gameId]);

  return details;
}

/** The server's notes about the game, focusable so the page scrolls to them */
function NotesTab({ notes }: { notes: string }) {
  return (
    <Focusable style={{ fontSize: "15px" }} noFocusRing>
      <Markdown text={notes} />
    </Focusable>
  );
}

/** Game Info, Media, Notes and Saves, as Tender has them below the play bar. Notes only if the server has some. */
export function GameTabs({ game, appId, details }: { game: Game; appId: number; details: GameDetails | null }) {
  const notes = details?.notes?.trim() ? details.notes : null;
  const tabs = TABS.filter((t) => t !== "notes" || notes);
  const [selected, setTab] = useState<Tab>("info");
  const tab = tabs.includes(selected) ? selected : "info";

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: "20px" }}>
      <style>{STYLE}</style>
      <TabBar tabs={tabs} tab={tab} onSelect={setTab} />
      {tab === "info" && <GameInfoTab gameId={game.id} appId={appId} details={details} />}
      {tab === "media" && <MediaTab gameId={game.id} details={details} />}
      {tab === "notes" && notes && <NotesTab notes={notes} />}
      {tab === "saves" && <SavesTab game={game} />}
    </div>
  );
}
