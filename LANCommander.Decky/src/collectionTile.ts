import { fakeRenderComponent, findModule } from "@decky/ui";
import { useEffect, useState } from "react";
import { steamScopes } from "./steam";

// Steam's tile for a collection, with the covers of its games, as its own Game Info shows them. Its module
// exports it with a grid of them and a drop target, all MobX observers whose code can't be told apart, and
// is found by the grid's sizes, or, in Steam built as modules, by the name its own Game Info uses.
let tile: any = undefined;

const isGridSizes = (value: any) => value && typeof value === "object" && value.childWidth > 0 && "gridColumnGap" in value;

const isTileModule = (m: any) => m && typeof m === "object" && Object.values(m).some(isGridSizes);

/**
 * The tile's module, from Steam's modules as they are now. Decky gathers them as the plugin loads, before a
 * Steam just started may have been able to run this one.
 */
function findTileModule(): any {
  const known = findModule(isTileModule);

  if (known) return known;

  let require: any;
  (window as any).webpackChunksteamui?.push([[Symbol("lancommander")], {}, (r: any) => (require = r)]);

  for (const [id, factory] of Object.entries<any>(require?.m ?? {})) {
    if (!String(factory).includes("gridColumnGap")) continue;

    try {
      const module = require(id);

      if (isTileModule(module)) return module;
    } catch (e) {
      // Not this one
    }
  }

  return null;
}

// How Steam's own Game Info draws the tile, by a name its build gives it
const TILE_IN_GAME_INFO = /\(\s*([\w$]+)\s*,\s*\{\s*bStartFocused:\s*!1\s*,\s*collection:/;

/** The tile among Steam's variables, as named by its own Game Info, in Steam built as modules */
function findInScopes(): any {
  for (const scope of steamScopes()) {
    for (const value of Object.values(scope)) {
      if (typeof value !== "function") continue;

      const source = String(value);

      if (!source.includes("GetCollectionListForAppID") || !source.includes("eCoverSize")) continue;

      const name = TILE_IN_GAME_INFO.exec(source)?.[1];
      const found = name ? scope[name] : undefined;

      if (found?.$$typeof || typeof found === "function") return found;
    }
  }

  return null;
}

function find(): any {
  const named = findInScopes();

  if (named) return named;

  const module = findTileModule();

  if (!module) return null;

  const collection = (window as any).collectionStore?.GetCollection?.("favorite");
  const candidates = Object.values(module).filter((value: any) => value?.$$typeof && typeof value.type === "function");

  for (const candidate of candidates as any[]) {
    try {
      const element = fakeRenderComponent(() => candidate.type({ collection, eCoverSize: 2 }));

      // The drop target draws without React's own hooks
      if (element?.props?.strTargetId !== undefined) continue;
    } catch (e) {
      // The grid wants its sizes; the tile wants React's own hooks, which only a real render has
      if (String(e).includes("childHeight")) continue;

      return candidate;
    }
  }

  return null;
}

/**
 * Looks for Steam's collection tile. It tells the tile apart by how it fails to draw outside React, so it
 * must not run while React draws. Steam runs the tile's code only once it has drawn a collection, so on a
 * Steam just started it isn't there yet.
 */
export function findCollectionTile(): void {
  if (tile) return;

  try {
    tile = find();
  } catch (e) {
    console.error("[LANCommander] Could not find Steam's collection tile", e);
    tile = null;
  }

  if (!tile) console.warn("[LANCommander] Steam's collection tile wasn't found, so the plugin draws its own");
}

/** Steam's collection tile, looked for again after drawing if it wasn't found before, or null */
export function useCollectionTile(): any {
  const [found, setFound] = useState<any>(() => tile ?? null);

  useEffect(() => {
    if (found) return;

    findCollectionTile();
    if (tile) setFound(() => tile);
  }, []);

  return found;
}

/** The size Steam's own Game Info gives the tiles */
export const COVER_SIZE_MEDIUM = 2;
export const TILE_SIZE = 185;
export const TILE_GAP = 22;
