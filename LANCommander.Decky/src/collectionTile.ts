import { fakeRenderComponent, findModule } from "@decky/ui";

// Steam's tile for a collection, with the covers of its games, as its own Game Info shows them. Its module
// exports it with a grid of them and a drop target, all MobX observers whose code can't be told apart, and
// is found by the grid's sizes.
let tile: any = undefined;

const isGridSizes = (value: any) => value && typeof value === "object" && value.childWidth > 0 && "gridColumnGap" in value;

function find(): any {
  const module = findModule((m: any) => m && typeof m === "object" && Object.values(m).some(isGridSizes));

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
 * must not run while React draws.
 */
export function findCollectionTile(): void {
  try {
    tile = find();
  } catch (e) {
    console.error("[LANCommander] Could not find Steam's collection tile", e);
    tile = null;
  }

  if (!tile) console.warn("[LANCommander] Steam's collection tile wasn't found, so the plugin draws its own");
}

/** Steam's collection tile, or null if it wasn't found */
export const getCollectionTile = (): any => tile ?? null;

/** The size Steam's own Game Info gives the tiles */
export const COVER_SIZE_MEDIUM = 2;
export const TILE_SIZE = 185;
export const TILE_GAP = 22;
