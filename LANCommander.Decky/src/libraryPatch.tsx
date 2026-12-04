import { routerHook } from "@decky/api";
import { findInReactTree } from "@decky/ui";
import { ReactElement } from "react";
import { GameCount, LibraryTab } from "./LibraryTab";
import { tabActions } from "./menus";

const TAB_ID = "LANCommander";
const MEMO = Symbol.for("react.memo");

// Steam draws the tabs two components below the route. More leaves room for it to change.
const MAX_DEPTH = 5;

const tab = () => ({
  id: TAB_ID,
  title: "LANCommander",
  content: <LibraryTab />,
  footer: tabActions(),
  renderTabAddon: () => <GameCount />,
});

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

      if (tabs) {
        if (!tabs.props.tabs.some((t: any) => t.id === TAB_ID)) {
          tabs.props = {
            ...tabs.props,
            tabs: [...tabs.props.tabs, tab()],
            // Steam falls back to its first tab for one it doesn't know
            activeTab: props?.tab === TAB_ID ? TAB_ID : tabs.props.activeTab,
          };
        }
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
