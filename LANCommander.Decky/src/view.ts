import { useEffect, useState } from "react";
import { Game } from "./backend";
import { getShortcutAppId } from "./shortcuts";
import { getLastPlayed } from "./steam";

export type SortOrder = "title" | "lastPlayed" | "installed";
export type Filter = "installed" | "notInstalled" | "inLibrary" | "updateAvailable";

interface View {
  sort: SortOrder;
  filters: Filter[];
}

const MATCHES: Record<Filter, (game: Game) => boolean> = {
  installed: (game) => game.installed,
  notInstalled: (game) => !game.installed,
  inLibrary: (game) => game.inLibrary,
  updateAvailable: (game) => game.updateAvailable,
};

const STORAGE_KEY = "lancommander-view";

let view: View = { sort: "title", filters: [], ...read() };
const listeners = new Set<(view: View) => void>();

function read(): Partial<View> {
  try {
    return JSON.parse(localStorage.getItem(STORAGE_KEY) ?? "{}");
  } catch {
    return {};
  }
}

function update(changes: Partial<View>) {
  view = { ...view, ...changes };
  localStorage.setItem(STORAGE_KEY, JSON.stringify(view));
  listeners.forEach((listener) => listener(view));
}

export function useView(): View {
  const [current, setCurrent] = useState(view);

  useEffect(() => {
    listeners.add(setCurrent);
    setCurrent(view);

    return () => void listeners.delete(setCurrent);
  }, []);

  return current;
}

export const getSort = () => view.sort;
export const setSort = (sort: SortOrder) => update({ sort });

export function setFilter(filter: Filter, on: boolean) {
  // No game is both
  const opposite = filter === "installed" ? "notInstalled" : filter === "notInstalled" ? "installed" : null;
  const others = view.filters.filter((f) => f !== filter && !(on && f === opposite));

  update({ filters: on ? [...others, filter] : others });
}

/** The games to show, in order. They come sorted by title, which is kept among equals. */
export function applyView(games: Game[], { sort, filters }: View): Game[] {
  const shown = games.filter((game) => filters.every((filter) => MATCHES[filter](game)));

  if (sort === "installed") return shown.sort((a, b) => Number(b.installed) - Number(a.installed));

  if (sort === "lastPlayed") {
    const played = new Map(shown.map((game) => [game, getLastPlayed(getShortcutAppId(game.id))]));

    return shown.sort((a, b) => played.get(b)! - played.get(a)!);
  }

  return shown;
}
