// The parts of Steam's own interface the plugin uses, which aren't public and can change

const steam = window as any;

export async function waitForSteam(): Promise<void> {
  await steam.App?.WaitForServicesInitialized?.();
}

export function shortcutExists(appId: number): boolean {
  return !!steam.appStore?.GetAppOverviewByAppID(appId);
}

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
