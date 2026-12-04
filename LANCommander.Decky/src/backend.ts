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
  actions: GameAction[];
} & Record<ArtworkKind, Media | null>;

export interface Listing {
  online: boolean;
  games: Game[];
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
