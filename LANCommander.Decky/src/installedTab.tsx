import { findInReactTree } from "@decky/ui";
import { cloneElement, isValidElement } from "react";
import { getShortcutAppId } from "./shortcuts";
import { getOverview } from "./steam";
import { getState } from "./store";

// Steam's Installed tab, and Unifideck's, which replaces it
const INSTALLED_TABS = ["Installed", "unifideck-installed"];

const isHidden = (appId: number) => !!(window as any).collectionStore?.BIsHidden?.(appId);

/** What Steam knows of each of the plugin's installed games */
function installedApps(): any[] {
  return (getState().listing?.games ?? [])
    .filter((game) => game.installed)
    .map((game) => getShortcutAppId(game.id))
    .map((appId) => appId !== undefined && getOverview(appId))
    .filter((app) => app);
}

/**
 * The tab's collection with the plugin's installed games as well. Neither Steam's nor Unifideck's counts
 * shortcuts it doesn't know as installed. It's made in the shape Unifideck's collections have, which is
 * what Steam's grid asks of one.
 */
function withInstalledGames(collection: any): any {
  const known = collection.apps instanceof Map ? new Set(collection.apps.keys()) : new Set(collection.apps ?? []);
  const missing = installedApps().filter((app) => !known.has(app.appid));

  if (!missing.length) return collection;

  const allApps = [...collection.allApps, ...missing];
  const visibleApps = [...collection.visibleApps, ...missing.filter((app) => !isHidden(app.appid))];
  const apps =
    collection.apps instanceof Map
      ? new Map([...collection.apps, ...missing.map((app): [number, any] => [app.appid, app])])
      : new Set([...(collection.apps ?? []), ...missing.map((app) => app.appid)]);

  return {
    id: collection.id,
    displayName: collection.displayName,
    allApps,
    visibleApps,
    apps,
    bIsDynamic: collection.bIsDynamic,
    bIsDeletable: false,
    bIsEditable: false,
    bAllowsDragAndDrop: false,
    AsDeletableCollection: () => null,
    AsEditableCollection: () => null,
    AsDragDropCollection: () => null,
    GetAppCountWithToolsFilter: (filter: any) =>
      typeof filter?.Matches === "function" ? visibleApps.filter((app) => filter.Matches(app)).length : visibleApps.length,
  };
}

/** The element with the collection replaced, wherever below it is */
function replaceCollection(element: any, collection: any): any {
  if (!isValidElement(element)) return element;

  const props: any = element.props;

  if (props.collection) return cloneElement(element as any, { collection });

  return isValidElement(props.children) ? cloneElement(element as any, {}, replaceCollection(props.children, collection)) : element;
}

/** Adds the plugin's installed games to the Installed tab */
export function addInstalledGames(tab: any): any {
  if (!INSTALLED_TABS.includes(tab?.id)) return tab;

  const original = findInReactTree(tab.content, (n: any) => n?.props?.collection)?.props?.collection;

  if (!original) return tab;

  const collection = withInstalledGames(original);

  if (collection === original) return tab;

  return {
    ...tab,
    content: replaceCollection(tab.content, collection),
    renderTabAddon: () => {
      const count = tab.renderTabAddon?.();

      if (count?.props?.collection) return cloneElement(count, { collection });

      // Unifideck's is the number itself
      return typeof count?.props?.children === "number" ? cloneElement(count, {}, collection.visibleApps.length) : count;
    },
  };
}
