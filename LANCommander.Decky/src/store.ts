import { useEffect, useState } from "react";
import { getGames, Listing, refreshGames } from "./backend";
import { syncShortcuts } from "./shortcuts";

export interface State {
  listing: Listing | null;
  refreshing: boolean;
  error: string | null;
}

const MIN_REFRESH_INTERVAL = 60_000;

let state: State = { listing: null, refreshing: false, error: null };
let lastRefresh = 0;
// Asked for while a refresh ran, which may have been too early to see what changed
let refreshAgain = false;
const listeners = new Set<(state: State) => void>();

function update(changes: Partial<State>) {
  state = { ...state, ...changes };
  listeners.forEach((listener) => listener(state));
}

export const getState = () => state;

export function useStore(): State {
  const [current, setCurrent] = useState(state);

  useEffect(() => {
    listeners.add(setCurrent);
    setCurrent(state);

    return () => void listeners.delete(setCurrent);
  }, []);

  return current;
}

/** Shows the games as last listed */
export async function load(): Promise<void> {
  const listing = await getGames();

  if (listing && !state.listing) update({ listing });
}

/** Asks the launcher for the games, unless it was just asked */
export async function refresh(force = false): Promise<void> {
  if (state.refreshing) {
    refreshAgain ||= force;
    return;
  }

  if (!force && Date.now() - lastRefresh < MIN_REFRESH_INTERVAL) return;

  lastRefresh = Date.now();
  update({ refreshing: true });

  try {
    const { listing, error } = await refreshGames();

    update({ listing: listing ?? state.listing, error: error ?? null });

    if (listing) await syncShortcuts(listing.games, listing.online);
  } catch (e) {
    console.error("[LANCommander] Could not refresh the games", e);
    update({ error: "Could not refresh the games" });
  } finally {
    update({ refreshing: false });
  }

  if (refreshAgain) {
    refreshAgain = false;
    await refresh(true);
  }
}
