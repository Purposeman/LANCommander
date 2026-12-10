import { afterPatch, DialogButton, findInReactTree, Focusable, playSectionClasses } from "@decky/ui";
import { routerHook } from "@decky/api";
import { ReactNode, useEffect, useState } from "react";
import { createPortal } from "react-dom";
import { cancelInstall, Game, GameDetails } from "./backend";
import { GameTabs, useDetails } from "./GameTabs";
import { formatBytes, useInstalls } from "./installs";
import { findGameId } from "./shortcuts";
import { localize } from "./steam";
import { useStore } from "./store";

const ROUTE = "/library/app/:appid";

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

const classes = playSectionClasses as Record<string, string>;

/** A stat like Steam's own Last Played: a small label above a value */
function Stat({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className={classes.GameStat} style={{ marginRight: "24px" }}>
      <div className={classes.GameStatRight}>
        <div className={classes.PlayBarLabel}>{label}</div>
        <div className={classes.PlayBarDetailLabel}>{children}</div>
      </div>
    </div>
  );
}

// Small enough for the play bar, centred on its line
const CANCEL_STYLE = { width: "auto", minWidth: 0, height: "40px", padding: "0 20px", margin: 0, lineHeight: "40px" };

/** The download size of a game not installed, or the install's progress and Cancel while it runs */
function PlayBarStatus({ game, details }: { game: Game; details: GameDetails | null }) {
  const { current, queued } = useInstalls();

  if (current?.gameId === game.id) {
    const fraction = current.totalBytes > 0 ? current.bytesDownloaded / current.totalBytes : null;

    return (
      <Focusable flow-children="horizontal" style={{ flex: 1, display: "flex", alignItems: "center", gap: "20px", marginRight: "24px" }}>
        <div style={{ flex: 1, minWidth: 0, whiteSpace: "nowrap" }}>
          {/* Two lines, as Steam's play bar cuts off a third */}
          <div style={{ display: "flex", alignItems: "center", gap: "10px" }}>
            <div className={classes.PlayBarLabel} style={{ color: "#1a9fff", flexShrink: 0 }}>
              {describeStatus(current.status)}
              {fraction !== null && ` ${Math.floor(fraction * 100)}%`}
            </div>
            <div style={{ flex: 1, height: "4px", borderRadius: "2px", background: "#ffffff26", overflow: "hidden" }}>
              <div style={{ width: `${(fraction ?? 0) * 100}%`, height: "100%", background: "#1a9fff", transition: "width 0.5s" }} />
            </div>
          </div>
          <div className={classes.PlayBarDetailLabel} style={{ fontSize: "14px", overflow: "hidden", textOverflow: "ellipsis" }}>
            {[
              current.totalBytes > 0 && `${formatBytes(current.bytesDownloaded)} of ${formatBytes(current.totalBytes)}`,
              current.transferSpeed > 0 && `${formatBytes(current.transferSpeed)}/s`,
            ]
              .filter(Boolean)
              .join(" · ") || "\u00a0"}
          </div>
        </div>
        <DialogButton style={CANCEL_STYLE} onClick={() => cancelInstall(game.id)}>
          {localize("#Button_Cancel", "Cancel")}
        </DialogButton>
      </Focusable>
    );
  }

  if (queued.some((item) => item.gameId === game.id)) {
    return (
      <Focusable flow-children="horizontal" style={{ display: "flex", alignItems: "center", gap: "16px" }}>
        <Stat label="Download">Waiting</Stat>
        <DialogButton style={CANCEL_STYLE} onClick={() => cancelInstall(game.id)}>
          {localize("#Button_Cancel", "Cancel")}
        </DialogButton>
      </Focusable>
    );
  }

  if (!game.installed && details?.installSize) return <Stat label="Space Required">{formatBytes(details.installSize)}</Stat>;

  return null;
}

/**
 * Draws the status into Steam's play bar, next to Last Played and Play Time. It belongs to this page, so it's
 * drawn from here into a place kept in the bar, which is put back if Steam draws the bar anew.
 */
function InPlayBar({ near, wide, children }: { near: HTMLElement | null; wide: boolean; children: ReactNode }) {
  const [place, setPlace] = useState<HTMLElement | null>(null);

  useEffect(() => {
    if (!near) return;

    const element = near.ownerDocument.createElement("div");
    element.style.display = "flex";
    element.style.alignItems = "center";

    function attach() {
      const panel = near?.parentElement;
      const stats = panel?.querySelector(`.${classes.StatusAndStats}`);

      // First, right after Play or Install
      if (stats && (element.parentElement !== stats || stats.firstChild !== element)) stats.insertBefore(element, stats.firstChild);
    }

    attach();
    setPlace(element);

    const timer = setInterval(attach, 1000);

    return () => {
      clearInterval(timer);
      element.remove();
    };
  }, [near]);

  // While it's wide, it takes the place of Last Played and Play Time, as Steam's own downloads do
  useEffect(() => {
    if (!place) return;

    const steamStats = () => [...(place.parentElement?.children ?? [])].filter((e) => e !== place) as HTMLElement[];

    place.style.flex = wide ? "1 1 auto" : "";
    if (wide) steamStats().forEach((e) => (e.style.display = "none"));

    return () => steamStats().forEach((e) => (e.style.display = ""));
  }, [place, wide]);

  return place ? createPortal(children, place) : null;
}

/** Tender's tabs with the game's information from LANCommander, and the install's status in the play bar */
export function GameInfo({ appId }: { appId: number }) {
  const gameId = findGameId(appId);
  const { listing } = useStore();
  const game = gameId ? listing?.games.find((g) => g.id === gameId) : undefined;
  const [element, setElement] = useState<HTMLDivElement | null>(null);
  const details = useDetails(game?.id);
  const { current, queued } = useInstalls();
  const installing = !!game && (current?.gameId === game.id || queued.some((item) => item.gameId === game.id));

  if (!game) return null;

  return (
    // Room at the bottom, so the last of it scrolls clear of Steam's footer
    <div ref={setElement} style={{ padding: "16px 2.8vw 72px", display: "flex", flexDirection: "column", gap: "16px" }}>
      <InPlayBar near={element} wide={installing}>
        <PlayBarStatus game={game} details={details} />
      </InPlayBar>
      <GameTabs game={game} appId={appId} details={details} />
    </div>
  );
}

/** Puts the game's information right below the play bar, above Steam's own sections */
function addInfo(rendered: any, appId: number): any {
  // Only the plugin's own games get it
  if (!findGameId(appId)) return rendered;

  // The play bar is the first of the sections, which all get the page's details
  const isPlayBar = (child: any) => child?.props?.setSections && child?.props?.overview;
  const children = findInReactTree(
    rendered,
    (n: any) => Array.isArray(n?.props?.children) && n.props.children.some(isPlayBar),
  )?.props?.children;

  if (children && !children.some((child: any) => child?.key === "lancommander-info")) {
    children.splice(children.findIndex(isPlayBar) + 1, 0, <GameInfo key="lancommander-info" appId={appId} />);

    // Steam's Activity, Your Stuff, Community and Game Info, which the tabs replace
    const steamTabs = children.findIndex((child: any) => child?.props?.children?.props?.fnOnCancelFromTabHeader !== undefined);

    if (steamTabs >= 0) children.splice(steamTabs, 1);
  }

  return rendered;
}

// The same component has to get the same replacement every time, or React starts it over
const replacements = new WeakMap<Function, Function>();

function replaceSections(Sections: any): any {
  if (typeof Sections !== "function" || Sections.prototype?.isReactComponent) return Sections;

  let replacement = replacements.get(Sections);

  if (!replacement) {
    replacement = (props: any) => addInfo(Sections(props), props?.overview?.appid ?? 0);
    replacements.set(Sections, replacement);
  }

  return replacement;
}

/**
 * Adds the game's information from LANCommander to Steam's page for each of its shortcuts. The page says
 * which component draws the play bar and the sections below it, through a context, so that component is
 * replaced with one that adds to what it draws. Patching the components in between doesn't last: one is
 * a MobX observer, which renders without its patched render after the first time.
 */
export function addGameInfo(): () => void {
  const patch = routerHook.addPatch(ROUTE, (tree: any) => {
    const route = findInReactTree(tree, (node: any) => node?.renderFunc);

    if (!route) return tree;

    afterPatch(route, "renderFunc", (_: any, rendered: any) => {
      const provider = findInReactTree(
        rendered,
        (n: any) => typeof n?.props?.value === "function" && n?.props?.children?.props?.overview,
      );

      if (provider) provider.props.value = replaceSections(provider.props.value);

      return rendered;
    });

    return tree;
  });

  return () => routerHook.removePatch(ROUTE, patch);
}
