import { ArtworkKind, Game, getArtwork, getSettings, getShortcuts, setShortcut, Shortcut } from "./backend";
import { addToCollection, removeFromCollection } from "./collection";
import { apps, shortcutExists, waitForSteam } from "./steam";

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

/** Gives every installed game a Steam shortcut, and removes those of games that were uninstalled */
export function syncShortcuts(games: Game[]): Promise<void> {
  // One at a time, or a game could get two
  syncing = syncing
    .then(() => sync(games))
    .catch((e) => console.error("[LANCommander] Could not update the Steam shortcuts", e));

  return syncing;
}

async function sync(games: Game[]) {
  // Before Steam has loaded its library, every shortcut seems to be missing
  await waitForSteam();

  const { runScript } = await getSettings();

  for (const game of games) {
    try {
      if (game.installed) {
        await ensureShortcut(game, runScript);
      } else if (shortcuts[game.id]) {
        await removeShortcut(game.id);
      }
    } catch (e) {
      console.error(`[LANCommander] Could not update the Steam shortcut of ${game.title}`, e);
    }
  }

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

    apps().SetShortcutName(appId, game.title);
    apps().SetShortcutLaunchOptions(appId, game.id);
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

  await setShortcut(gameId, null);
  delete shortcuts[gameId];
}

async function save(gameId: string, shortcut: Shortcut) {
  shortcuts[gameId] = shortcut;
  await setShortcut(gameId, shortcut);
}
