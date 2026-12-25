// The parts of Steam's own interface the plugin uses, which aren't public and can change

const steam = window as any;

export async function waitForSteam(): Promise<void> {
  await steam.App?.WaitForServicesInitialized?.();
}

/** What Steam knows about a game in its library */
export const getOverview = (appId: number): any => steam.appStore?.GetAppOverviewByAppID(appId);

export const shortcutExists = (appId: number): boolean => !!getOverview(appId);

/** Steam starts shortcuts by a 64-bit id made from their app id */
export function toGameId(appId: number): string {
  return ((BigInt(appId >>> 0) << 32n) | 0x02000000n).toString();
}

export function toAppId(gameId: string): number {
  try {
    const id = BigInt(gameId);
    return Number(id >> 32n || id);
  } catch {
    return 0;
  }
}

export function runShortcut(appId: number): void {
  // 100 is the launch source Steam's own library uses
  steam.SteamClient.Apps.RunGame(toGameId(appId), "", -1, 100);
}

export const apps = () => steam.SteamClient.Apps;

/** When a shortcut was last played, in seconds since 1970, or 0 if it wasn't */
export const getLastPlayed = (appId?: number): number =>
  (appId !== undefined && getOverview(appId)?.rt_last_time_played) || 0;

/** One of Steam's own texts, in its language */
export function localize(token: string, fallback: string): string {
  const text = steam.LocalizationManager?.LocalizeString?.(token);

  return text && text !== token ? text : fallback;
}

/**
 * The variables of Steam's own code, which Decky gathers since Steam was built as modules that export
 * little. Older Steam and Decky have none.
 */
export function steamScopes(): any[] {
  const scopes = steam.DFL?.moduleScopes;

  return scopes ? [...scopes.values()].filter((scope: any) => scope && typeof scope === "object") : [];
}
