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
}

/**
 * Shows the shortcut of a game that isn't installed as Steam shows its own games that aren't: with Install
 * instead of Play, and outside the Installed tab.
 */
export function setInstalled(appId: number, isInstalled: boolean): void {
  installed.set(appId, isInstalled);
  apply(appId);
}

export function forget(appId: number): void {
  installed.delete(appId);
  sizes.delete(appId);
}

/** Steam writes its own data over the change whenever a shortcut changes, so it's made again */
export function keepInstallState(): () => void {
  let timer: ReturnType<typeof setTimeout> | undefined;

  const registration = apps().RegisterForAppOverviewChanges(() => {
    // After Steam has taken in the change
    clearTimeout(timer);
    timer = setTimeout(() => {
      installed.forEach((_, appId) => apply(appId));
      sizes.forEach((_, appId) => applySize(appId));
    }, 0);
  });

  return () => {
    clearTimeout(timer);
    registration?.unregister();
  };
}

// Each shortcut's game's size on disk, by app id
const sizes = new Map<number, string>();

function applySize(appId: number) {
  const overview = getOverview(appId);
  const size = sizes.get(appId);

  if (overview && size && overview.size_on_disk !== size) overview.size_on_disk = size;
}

/** The game's size on disk, which Steam sorts by, kept as text as Steam keeps it for its own games */
export function setSizeOnDisk(appId: number, bytes: number | null | undefined): void {
  if (!bytes) return;

  sizes.set(appId, String(bytes));
  applySize(appId);
}
