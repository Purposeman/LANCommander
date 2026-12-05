import { routerHook } from "@decky/api";
import { findInReactTree } from "@decky/ui";
import { cloneElement, ReactElement, ReactNode, useEffect } from "react";
import { addInstalledGames } from "./installedTab";
import { refresh } from "./store";
import { getTabCollection } from "./tabCollection";

const TAB_ID = "LANCommander";
const MEMO = Symbol.for("react.memo");

// Steam draws the tabs two components below the route. More leaves room for it to change.
const MAX_DEPTH = 5;

const TITLE = "LANCommander";

/** Asks the launcher for the games when the tab is opened, unless it was just asked */
function Refreshing({ children }: { children: ReactNode }) {
  useEffect(() => void refresh(), []);

  return <>{children}</>;
}

/**
 * The tab, made from Steam's own All Games tab with the plugin's games instead, so they're shown, sorted,
 * filtered and opened as all others are
 */
function makeTab(tabs: any[]): any {
  const collection = getTabCollection();

  // Steam's own tabs first, as Unifideck replaces All Games with its own
  const rank = (tab: any) => ["AllGames", "Favorites"].indexOf(tab.id) >>> 0;
  const source = [...tabs]
    .sort((a, b) => rank(a) - rank(b))
    .map((tab) => ({ tab, grid: findInReactTree(tab.content, (n: any) => n?.props?.collection && "eSortBy" in n.props) }))
    .find(({ grid }) => grid);

  if (!collection || !source) {
    console.warn("[LANCommander] Steam's library grid wasn't found, so the tab can't be added");
    return null;
  }

  const { tab, grid } = source;

  // The provider gives the grid its label
  const provider = findInReactTree(tab.content, (n: any) => n?.props?.value && "label" in n.props.value && n.props.children);
  const content = cloneElement(grid, { collection });

  return {
    ...tab,
    id: TAB_ID,
    title: TITLE,
    content: (
      <Refreshing>
        {provider ? cloneElement(provider, { value: { ...provider.props.value, label: TITLE } }, content) : content}
      </Refreshing>
    ),
    renderTabAddon: () => {
      const count = tab.renderTabAddon?.();
      return count?.props?.collection ? cloneElement(count, { collection }) : null;
    },
  };
}

// Steam's tab of games outside Steam, and Unifideck's, which the tab goes before
const NON_STEAM_TABS = ["unifideck-nonsteam", "DesktopApps"];

/** Before the Non-Steam tab, or else after Unifideck's tabs, or else last */
function withTab(tabs: any[], tab: any): any[] {
  let index = tabs.findIndex((t) => NON_STEAM_TABS.includes(t?.id));

  if (index < 0) {
    const lastUnifideck = tabs.map((t) => String(t?.id).startsWith("unifideck-")).lastIndexOf(true);
    index = lastUnifideck < 0 ? tabs.length : lastUnifideck + 1;
  }

  return [...tabs.slice(0, index), tab, ...tabs.slice(index)];
}

/**
 * Adds a tab to Steam's library. Its tabs are made inside components that can't be reached from the
 * outside, so those on the way there are replaced with ones that render the original and change the result.
 */
export function addLibraryTab(): () => void {
  let active = true;

  // The same component has to get the same replacement every time, or React starts it over
  const replacements = new Map<unknown, unknown>();
  const replaced = new Set<unknown>();

  function replaceType(type: any, depth: number): any {
    if (replaced.has(type)) return type;

    const existing = replacements.get(type);
    if (existing) return existing;

    let replacement: any;

    if (typeof type === "function" && !type.prototype?.isReactComponent) {
      replacement = (props: any) => change(type(props), props, depth - 1);
    } else if (type?.$$typeof === MEMO && typeof type.type === "function" && !type.type.prototype?.isReactComponent) {
      replacement = { ...type, type: (props: any) => change(type.type(props), props, depth - 1) };
    } else {
      return type;
    }

    replacements.set(type, replacement);
    replaced.add(replacement);

    return replacement;
  }

  function change(tree: any, props: any, depth: number): any {
    if (!active || !tree) return tree;

    try {
      const tabs = findInReactTree(
        tree,
        (node: any) => Array.isArray(node?.props?.tabs) && "activeTab" in node.props && "onShowTab" in node.props,
      );

      if (tabs && !tabs.props.tabs.some((t: any) => t.id === TAB_ID)) {
        let list = tabs.props.tabs.map(addInstalledGames);
        const tab = makeTab(list);

        if (tab) list = withTab(list, tab);

        tabs.props = {
          ...tabs.props,
          tabs: list,
          // Steam falls back to its first tab for one it doesn't know
          activeTab: props?.tab === TAB_ID ? TAB_ID : tabs.props.activeTab,
        };
      } else if (depth > 0) {
        forEachElement(tree, (element) => {
          element.type = replaceType(element.type, depth);
        });
      }
    } catch (e) {
      console.error("[LANCommander] Could not add the library tab", e);
    }

    return tree;
  }

  const patch = routerHook.addPatch("/library", (route: any) => change(route, route, MAX_DEPTH));

  return () => {
    active = false;
    routerHook.removePatch("/library", patch);
  };
}

function forEachElement(node: any, visit: (element: ReactElement & { type: any }) => void) {
  if (Array.isArray(node)) {
    node.forEach((child) => forEachElement(child, visit));
  } else if (node?.$$typeof && node.props) {
    visit(node);
    forEachElement(node.props.children, visit);
  } else if (node && typeof node === "object" && node.children) {
    // A route's own props
    forEachElement(node.children, visit);
  }
}
