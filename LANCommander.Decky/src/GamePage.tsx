import { afterPatch, DialogButton, findInReactTree, Focusable, ProgressBarWithInfo } from "@decky/ui";
import { routerHook } from "@decky/api";
import { cancelInstall } from "./backend";
import { GameTabs } from "./GameTabs";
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

/** The install's progress while it runs, and Tender's tabs with the game's information from LANCommander */
export function GameInfo({ appId }: { appId: number }) {
  const gameId = findGameId(appId);
  const { listing } = useStore();
  const game = gameId && listing?.games.find((g) => g.id === gameId);

  if (!game) return null;

  return (
    <div style={{ padding: "16px 2.8vw", display: "flex", flexDirection: "column", gap: "16px" }}>
      <InstallProgress gameId={game.id} />
      <GameTabs game={game} appId={appId} />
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
