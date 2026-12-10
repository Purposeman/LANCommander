import { apps, getOverview } from "./steam";

// Steam's display status of a game that isn't installed, and of a shortcut, which always seems installed
const NOT_INSTALLED = 9;
const INSTALLED = 11;

// Whether each shortcut's game is installed, by app id
const installed = new Map<number, boolean>();

function localData(appId: number): any {
  const data = getOverview(appId)?.per_client_data;

  return data?.find?.((client: any) => client.clientid === "0") ?? data?.[0];
}

function apply(appId: number) {
  const data = localData(appId);
  const isInstalled = installed.get(appId);

  if (!data || isInstalled === undefined || data.installed === isInstalled) return;

  // Steam's data is observable, so the library, the game's page and its menu follow
  data.installed = isInstalled;
  data.display_status = isInstalled ? INSTALLED : NOT_INSTALLED;
  updateCollections(appId);
}

// The games whose dynamic collections, such as one of what's installed, are to be worked out again
const changed = new Set<number>();
let updateTimer: ReturnType<typeof setTimeout> | undefined;

/** Steam works out its dynamic collections again only when it changes a game itself */
function updateCollections(appId: number) {
  changed.add(appId);
  clearTimeout(updateTimer);

  updateTimer = setTimeout(() => {
    const overviews = [...changed].map(getOverview).filter(Boolean);
    changed.clear();

    try {
      (window as any).collectionStore?.OnAppOverviewChange?.(overviews, []);
    } catch (e) {
      console.error("[LANCommander] Could not update Steam's dynamic collections", e);
    }
  }, 0);
}

/**
 * Shows the shortcut of a game that isn't installed as Steam shows its own games that aren't: with Install
 * instead of Play, and outside the Installed tab.
 */
export function setInstalled(appId: number, isInstalled: boolean): void {
  installed.set(appId, isInstalled);
  apply(appId);

  // Those Steam worked out before may hold it as Steam sees a shortcut: installed
  updateCollections(appId);
}

export function forget(appId: number): void {
  installed.delete(appId);
  sorting.delete(appId);
}

/** Steam writes its own data over the change whenever a shortcut changes, so it's made again */
export function keepInstallState(): () => void {
  let timer: ReturnType<typeof setTimeout> | undefined;

  const registration = apps().RegisterForAppOverviewChanges(() => {
    // After Steam has taken in the change
    clearTimeout(timer);
    timer = setTimeout(() => {
      installed.forEach((_, appId) => {
        apply(appId);
        // Steam has worked out its collections with what it wrote, whether or not it's still there
        updateCollections(appId);
      });
      sorting.forEach((_, appId) => applySorting(appId));
    }, 0);
  });

  return () => {
    clearTimeout(timer);
    registration?.unregister();
  };
}

// What Steam sorts each shortcut's game by, as Steam keeps it for its own games, by app id
interface Sorting {
  size_on_disk?: string;
  rt_original_release_date?: number;
  metacritic_score?: number;
}

const sorting = new Map<number, Sorting>();

function applySorting(appId: number) {
  const overview = getOverview(appId);
  const fields = sorting.get(appId);

  if (!overview || !fields) return;

  for (const [key, value] of Object.entries(fields) as [keyof Sorting, any][]) {
    if (overview[key] === value) continue;

    overview[key] = value;

    // Steam remembers the year it shows the game under
    if (key === "rt_original_release_date") overview.__cachedReleaseYearString = undefined;
  }
}

/**
 * What Steam sorts the game by. Its size is given only while it's installed, as Steam lists what isn't
 * installed after what is, and sizes on both sides would give it two sections of the same name, which
 * breaks the grid when the sorting is changed.
 */
export function setSorting(
  appId: number,
  game: { installed: boolean; installSize?: number | null; releasedOn?: string | null; metacritic?: number | null },
): void {
  const released = game.releasedOn ? Math.floor(Date.parse(game.releasedOn) / 1000) : NaN;

  sorting.set(appId, {
    ...sorting.get(appId),
    // Without one, Steam shows no size under the game, as for its own games that aren't installed
    size_on_disk: game.installed && game.installSize ? String(game.installSize) : undefined,
    ...(Number.isFinite(released) && released > 0 && { rt_original_release_date: released }),
    ...(game.metacritic && { metacritic_score: game.metacritic }),
  });
  applySorting(appId);
}

/** The game's Metascore, when it has been looked up */
export function setMetascore(appId: number, score: number): void {
  sorting.set(appId, { ...sorting.get(appId), metacritic_score: score });
  applySorting(appId);
}
