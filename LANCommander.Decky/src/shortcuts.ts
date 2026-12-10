import { addEventListener, removeEventListener } from "@decky/api";
import { ArtworkKind, Game, getArtwork, getSettings, getShortcuts, setShortcut, Shortcut } from "./backend";
import { addToCollection, removeFromCollection } from "./collection";
import { forget, setInstalled, setMetascore, setSorting } from "./overview";
import { setTabApps } from "./tabCollection";
import { apps, getOverview, shortcutExists, waitForSteam } from "./steam";

// Steam's number for each kind of image
const ARTWORK: [ArtworkKind, number][] = [
  ["cover", 0],
  ["background", 1],
  ["logo", 2],
  ["grid", 3],
];

let shortcuts: Record<string, Shortcut> = {};
let syncing: Promise<void> = Promise.resolve();

export async function loadShortcuts(): Promise<void> {
  shortcuts = await getShortcuts();
}

export const getShortcutAppId = (gameId: string): number | undefined => shortcuts[gameId]?.appId;

export const findGameId = (appId: number): string | undefined =>
  Object.keys(shortcuts).find((gameId) => shortcuts[gameId].appId === appId);

/** Gives the shortcuts the Metascores the backend looks up after a refresh, so Steam can sort by them */
export function followMetascores(): () => void {
  const listener = addEventListener<[string, number]>("metascore", (gameId, score) => {
    const appId = getShortcutAppId(gameId);

    if (appId) setMetascore(appId, score);
  });

  return () => removeEventListener("metascore", listener);
}

/**
 * Gives every game a Steam shortcut, as Unifideck does, so Steam's own library, game page and menus show
 * them. Those of games the user no longer has are removed.
 */
export function syncShortcuts(games: Game[], online: boolean): Promise<void> {
  // One at a time, or a game could get two
  syncing = syncing
    .then(() => sync(games, online))
    .catch((e) => console.error("[LANCommander] Could not update the Steam shortcuts", e));

  return syncing;
}

async function sync(games: Game[], online: boolean) {
  // Before Steam has loaded its library, every shortcut seems to be missing
  await waitForSteam();

  const { runScript } = await getSettings();

  for (const game of games) {
    try {
      await ensureShortcut(game, runScript);
      setInstalled(shortcuts[game.id].appId, game.installed);
      setSorting(shortcuts[game.id].appId, game);

      // The collection holds what's installed
      if (!game.installed) removeFromCollection(shortcuts[game.id].appId);
    } catch (e) {
      console.error(`[LANCommander] Could not update the Steam shortcut of ${game.title}`, e);
    }
  }

  // Without the server, only the games in the user's own library are listed
  const listed = new Set(games.map((game) => game.id));
  const gone = online ? Object.keys(shortcuts).filter((id) => !listed.has(id)) : [];

  for (const gameId of gone) {
    try {
      await removeShortcut(gameId);
    } catch (e) {
      console.error(`[LANCommander] Could not remove the Steam shortcut of game ${gameId}`, e);
    }
  }

  setTabApps(games.filter((game) => shortcuts[game.id]).map((game) => shortcuts[game.id].appId));

  await addToCollection(
    games.filter((game) => game.installed && shortcuts[game.id]).map((game) => shortcuts[game.id].appId),
  );
}

async function ensureShortcut(game: Game, runScript: string) {
  let shortcut = shortcuts[game.id];

  if (!shortcut || !shortcutExists(shortcut.appId)) {
    const directory = runScript.slice(0, runScript.lastIndexOf("/"));
    const appId = (await apps().AddShortcut(game.title, `"${runScript}"`, `"${directory}"`, "")) >>> 0;

    shortcut = { appId, artwork: {} };
    await save(game.id, shortcut);

    // Steam needs a moment before a new shortcut takes changes, and more before it's in the library
    for (let i = 0; i < 10 && (i === 0 || !shortcutExists(appId)); i++) {
      await new Promise((resolve) => setTimeout(resolve, 500));
    }

    apps().SetShortcutLaunchOptions(appId, game.id);
  }

  // Steam sometimes misses the name of a shortcut just made and names it after the script it runs
  const name = getOverview(shortcut.appId)?.display_name;

  if (name !== undefined && name !== game.title) {
    apps().SetShortcutName(shortcut.appId, game.title);
  }

  for (const [kind, assetType] of ARTWORK) {
    const media = game[kind];
    const version = media && `${media.id}-${media.crc32}`;

    // An image the user chose in Steam stays until the one in LANCommander changes
    if (!version || shortcut.artwork[kind] === version) continue;

    const image = await getArtwork(game.id, kind);

    if (!image) continue;

    await apps().SetCustomArtworkForApp(shortcut.appId, image.data, image.type, assetType);

    shortcut = { ...shortcut, artwork: { ...shortcut.artwork, [kind]: version } };
    await save(game.id, shortcut);
  }
}

async function removeShortcut(gameId: string) {
  const { appId } = shortcuts[gameId];

  if (shortcutExists(appId)) {
    removeFromCollection(appId);
    apps().RemoveShortcut(appId);
  }

  forget(appId);

  await setShortcut(gameId, null);
  delete shortcuts[gameId];
}

async function save(gameId: string, shortcut: Shortcut) {
  shortcuts[gameId] = shortcut;
  await setShortcut(gameId, shortcut);
}
