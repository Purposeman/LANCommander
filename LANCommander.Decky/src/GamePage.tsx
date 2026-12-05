import {
  createReactTreePatcher,
  DialogButton,
  afterPatch,
  findInReactTree,
  Focusable,
  ModalRoot,
  ProgressBarWithInfo,
  showModal,
} from "@decky/ui";
import { routerHook } from "@decky/api";
import { Fragment, useEffect, useState } from "react";
import { cancelInstall, GameDetails, getDetails, getScreenshot, Image } from "./backend";
import { formatBytes, useInstalls } from "./installs";
import { findGameId } from "./shortcuts";
import { localize } from "./steam";

const ROUTE = "/library/app/:appid";

const toSource = (image: Image | null) =>
  image && `data:image/${image.type === "jpg" ? "jpeg" : "png"};base64,${image.data}`;

const STATUSES: Record<string, string> = {
  Starting: "Starting",
  Downloading: "Downloading",
  VerifyingFiles: "Verifying files",
  InstallingRedistributables: "Installing redistributables",
  InstallingMods: "Installing mods",
  InstallingExpansions: "Installing expansions",
  InstallingAddons: "Installing add-ons",
};

export const describeStatus = (status: string) => STATUSES[status] ?? status;

function InstallProgress({ gameId }: { gameId: string }) {
  const { current, queued } = useInstalls();

  if (current?.gameId === gameId) {
    return (
      <Focusable style={{ display: "flex", alignItems: "center", gap: "1em" }}>
        <div style={{ flex: 1 }}>
          <ProgressBarWithInfo
            nProgress={current.totalBytes > 0 ? (current.bytesDownloaded / current.totalBytes) * 100 : undefined}
            indeterminate={current.totalBytes === 0}
            sOperationText={[
              describeStatus(current.status),
              current.totalBytes > 0 && `${formatBytes(current.bytesDownloaded)} of ${formatBytes(current.totalBytes)}`,
              current.transferSpeed > 0 && `${formatBytes(current.transferSpeed)}/s`,
            ]
              .filter(Boolean)
              .join(" · ")}
          />
        </div>
        <DialogButton style={{ width: "auto", minWidth: 0 }} onClick={() => cancelInstall(gameId)}>
          {localize("#Button_Cancel", "Cancel")}
        </DialogButton>
      </Focusable>
    );
  }

  if (queued.some((item) => item.gameId === gameId)) {
    return (
      <Focusable style={{ display: "flex", alignItems: "center", gap: "1em" }}>
        <div style={{ flex: 1, opacity: 0.7 }}>Waiting to be installed</div>
        <DialogButton style={{ width: "auto", minWidth: 0 }} onClick={() => cancelInstall(gameId)}>
          {localize("#Button_Cancel", "Cancel")}
        </DialogButton>
      </Focusable>
    );
  }

  return null;
}

function Screenshot({ gameId, index, large }: { gameId: string; index: number; large: boolean }) {
  const [source, setSource] = useState<string | null>(null);

  useEffect(() => {
    let current = true;

    setSource(null);
    getScreenshot(gameId, index, large).then((image) => current && setSource(toSource(image)), () => {});

    return () => {
      current = false;
    };
  }, [gameId, index, large]);

  return source ? (
    <img src={source} style={{ display: "block", width: "100%", height: "100%", objectFit: large ? "contain" : "cover" }} />
  ) : null;
}

function ScreenshotViewer({ gameId, count, start, closeModal }: { gameId: string; count: number; start: number; closeModal?: () => void }) {
  const [index, setIndex] = useState(start);
  const step = (by: number) => setIndex((i) => (i + by + count) % count);

  return (
    <ModalRoot closeModal={closeModal}>
      <Focusable
        onActivate={() => step(1)}
        onOKActionDescription="Next"
        onSecondaryButton={() => step(-1)}
        onSecondaryActionDescription="Previous"
        onCancel={closeModal}
        style={{ height: "70vh" }}
      >
        <Screenshot gameId={gameId} index={index} large />
      </Focusable>
      <div style={{ textAlign: "center", marginTop: "0.5em", opacity: 0.7 }}>
        {index + 1} / {count}
      </div>
    </ModalRoot>
  );
}

function Facts({ details }: { details: GameDetails }) {
  const released = details.releasedOn && new Date(details.releasedOn);
  const facts: [string, string][] = [
    ["Released", released ? released.toLocaleDateString() : ""],
    ["Developer", details.developers.join(", ")],
    ["Publisher", details.publishers.join(", ")],
    ["Genres", details.genres.join(", ")],
  ];

  return (
    <div style={{ display: "grid", gridTemplateColumns: "auto 1fr", gap: "0.3em 1.5em", fontSize: "0.9em" }}>
      {facts
        .filter(([, value]) => value)
        .map(([label, value]) => (
          <Fragment key={label}>
            <div style={{ opacity: 0.6, textTransform: "uppercase" }}>{label}</div>
            <div>{value}</div>
          </Fragment>
        ))}
    </div>
  );
}

/** The game's description, details and screenshots from LANCommander, below Steam's own play bar */
export function GameInfo({ appId }: { appId: number }) {
  const gameId = findGameId(appId);
  const [details, setDetails] = useState<GameDetails | null>(null);

  useEffect(() => {
    if (!gameId) return;

    let current = true;

    // What was fetched before shows at once, and is then brought up to date
    getDetails(gameId, false)
      .then((result) => {
        if (current && result.details) setDetails(result.details);
        return getDetails(gameId, true);
      })
      .then((result) => current && result.details && setDetails(result.details))
      .catch((e) => console.error("[LANCommander] Could not get the game's details", e));

    return () => {
      current = false;
    };
  }, [gameId]);

  if (!gameId) return null;

  return (
    <div style={{ padding: "16px 2.8vw", display: "flex", flexDirection: "column", gap: "1.5em" }}>
      <InstallProgress gameId={gameId} />
      {details && (
        <>
          {(details.description || details.developers.length > 0) && (
            // Focusable, so the page scrolls down to it
            <Focusable onActivate={() => {}} style={{ display: "flex", gap: "2em", flexWrap: "wrap" }}>
              {details.description && (
                <div style={{ flex: "2 1 400px", whiteSpace: "pre-line", lineHeight: 1.5 }}>{details.description}</div>
              )}
              <div style={{ flex: "1 1 200px" }}>
                <Facts details={details} />
              </div>
            </Focusable>
          )}
          {details.screenshots.length > 0 && (
            <Focusable flow-children="horizontal" style={{ display: "flex", gap: "8px", overflowX: "auto", paddingBottom: "8px" }}>
              {details.screenshots.map((_, index) => (
                <Focusable
                  key={index}
                  onActivate={() =>
                    showModal(<ScreenshotViewer gameId={gameId} count={details.screenshots.length} start={index} />)
                  }
                  style={{ flex: "0 0 auto", width: "320px", height: "180px", borderRadius: "4px", overflow: "hidden", background: "#0004" }}
                >
                  <Screenshot gameId={gameId} index={index} large={false} />
                </Focusable>
              ))}
            </Focusable>
          )}
        </>
      )}
    </div>
  );
}

/** Adds the game's information from LANCommander to Steam's page for each of its shortcuts */
export function addGameInfo(): () => void {
  const patch = routerHook.addPatch(ROUTE, (tree: any) => {
    const route = findInReactTree(tree, (node: any) => node?.renderFunc);

    if (!route) return tree;

    let appId = 0;

    // Steam's play bar is a few components down: the page, its details, and the sections below the header
    const handler = createReactTreePatcher(
      [
        (node: any) => {
          const page = findInReactTree(node, (n: any) => n?.props?.children?.props?.overview)?.props?.children;

          appId = page?.props?.overview?.appid ?? 0;

          return page ?? null;
        },
        (node: any) => findInReactTree(node, (n: any) => n?.props?.bFastRender !== undefined && n?.props?.onWaypointEnter),
        (node: any) => findInReactTree(node, (n: any) => n?.props?.setSections),
        (node: any) => findInReactTree(node, (n: any) => n?.props?.setSections),
      ],
      (_: any, rendered: any) => {
        // Only the plugin's own games get it
        if (!findGameId(appId)) return rendered;

        const isPlayBar = (child: any) => child?.props?.onNav && child?.props?.setSections;
        const children = findInReactTree(
          rendered,
          (n: any) => Array.isArray(n?.props?.children) && n.props.children.some(isPlayBar),
        )?.props?.children;

        if (!children || children.some((child: any) => child?.key === "lancommander-info")) return rendered;

        // Right below the play bar, above Steam's own sections
        children.splice(children.findIndex(isPlayBar) + 1, 0, <GameInfo key="lancommander-info" appId={appId} />);

        return rendered;
      },
      "LANCommander",
    );

    afterPatch(route, "renderFunc", handler);

    return tree;
  });

  return () => routerHook.removePatch(ROUTE, patch);
}
