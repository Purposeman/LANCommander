import { callable } from "@decky/api";

export interface Media {
  id: string;
  crc32: string | null;
}

export interface GameAction {
  id: string;
  name: string;
}

export type ArtworkKind = "cover" | "background" | "logo" | "grid";

export type Game = {
  id: string;
  title: string;
  sortTitle: string;
  installed: boolean;
  updateAvailable: boolean;
  inLibrary: boolean;
  /** Bytes on disk once installed, if known */
  installSize?: number | null;
  releasedOn?: string | null;
  /** The Metascore, once it has been looked up */
  metacritic?: number | null;
  actions: GameAction[];
} & Record<ArtworkKind, Media | null>;

export interface Listing {
  online: boolean;
  games: Game[];
  installDirectories?: string[];
}

export interface GameDetails {
  id: string;
  title: string;
  description: string | null;
  /** The server's notes about the game, in Markdown */
  notes?: string | null;
  releasedOn: string | null;
  developers: string[];
  publishers: string[];
  genres: string[];
  platforms: string[];
  collections: string[];
  screenshots: Media[];
  videos: { id: string; name: string | null; streamUrl: string }[];
  downloadSize?: number | null;
  installSize?: number | null;
}

export interface SaveInfo {
  id: string;
  createdOn: string;
  size: number;
}

export interface InstallItem {
  gameId: string;
  title: string;
  directory: string;
}

export interface InstallProgress extends InstallItem {
  status: string;
  bytesDownloaded: number;
  totalBytes: number;
  transferSpeed: number;
}

export interface Installs {
  current: InstallProgress | null;
  queued: InstallItem[];
}

export interface InstallDirectory {
  path: string;
  /** Bytes left, or null if the folder isn't there, as with a card that's been taken out */
  free: number | null;
}

export interface Addon {
  id: string;
  title: string;
  type: string;
  /** Meant for this computer's platform, and so selected to begin with */
  selected: boolean;
}

/** The launcher's question which save to use, as a game starts and the server's differs from this computer's */
export interface SavePrompt {
  gameId: string;
  gameTitle: string;
  latestSaveId: string;
  latestSaveCreatedOn: string;
  /** When the save this computer last synced was made, or null if it hasn't synced one */
  localSaveCreatedOn: string | null;
  /** When the save files here were last changed */
  localFilesModifiedOn: string | null;
}

export interface Image {
  type: "png" | "jpg";
  data: string;
}

export interface Shortcut {
  appId: number;
  artwork: Partial<Record<ArtworkKind, string>>;
}

export interface Settings {
  launcher: string | null;
  dataDir: string | null;
  home: string;
  runScript: string;
  version: string | null;
}

export const getSettings = callable<[], Settings>("get_settings");
export const setPath = callable<[name: "launcher" | "dataDir", path: string | null], Settings>("set_path");
export const getGames = callable<[], Listing | null>("get_games");
export const refreshGames = callable<[], { listing?: Listing; error?: string }>("refresh_games");
export const getThumbnail = callable<[gameId: string], Image | null>("get_thumbnail");
export const getArtwork = callable<[gameId: string, kind: ArtworkKind], Image | null>("get_artwork");
export const getShortcuts = callable<[], Record<string, Shortcut>>("get_shortcuts");
export const setShortcut = callable<[gameId: string, shortcut: Shortcut | null], void>("set_shortcut");
export const chooseAction = callable<[gameId: string, actionId: string], void>("choose_action");
export const getInstallDirectories = callable<[], InstallDirectory[]>("get_install_directories");
export const getInstalls = callable<[], Installs>("get_installs");
export const getAddons = callable<[gameId: string], { addons: Addon[]; error?: string }>("get_addons");
export const installGame = callable<[gameId: string, directory: string, addons: string[] | null], void>("install_game");
export const cancelInstall = callable<[gameId: string], void>("cancel_install");
export const getDetails = callable<[gameId: string, fresh: boolean], { details: GameDetails | null; error?: string }>("get_details");
export const getScreenshot = callable<[gameId: string, index: number, large: boolean], Image | null>("get_screenshot");
export const getSaves = callable<[gameId: string], { saves: SaveInfo[]; error?: string }>("get_saves");
export const restoreSave = callable<[gameId: string, saveId: string], { error?: string }>("restore_save");
export const getSavePrompts = callable<[], SavePrompt[]>("get_save_prompts");
export const savePromptShown = callable<[gameId: string], void>("save_prompt_shown");
export const answerSavePrompt = callable<[gameId: string, useServer: boolean], void>("answer_save_prompt");
export const getVideoUrl = callable<[gameId: string, index: number], string | null>("get_video_url");
export const uninstallGame = callable<[gameId: string], { error?: string }>("uninstall_game");
export const getMetacritic = callable<[gameId: string], number | null>("get_metacritic");
