import { addEventListener, removeEventListener, toaster } from "@decky/api";
import { useEffect, useState } from "react";
import { getInstalls, InstallItem, Installs } from "./backend";
import { refresh } from "./store";

let installs: Installs = { current: null, queued: [] };
const listeners = new Set<(installs: Installs) => void>();

function update(next: Installs) {
  installs = next;
  listeners.forEach((listener) => listener(installs));
}

export const getInstallState = () => installs;

export function useInstalls(): Installs {
  const [current, setCurrent] = useState(installs);

  useEffect(() => {
    listeners.add(setCurrent);
    setCurrent(installs);

    return () => void listeners.delete(setCurrent);
  }, []);

  return current;
}

/** How far the game has come, if it's being installed or waits to be */
export function installOf(installs: Installs, gameId: string): { progress: number | null } | undefined {
  const { current, queued } = installs;

  if (current?.gameId === gameId) {
    return { progress: current.totalBytes > 0 ? current.bytesDownloaded / current.totalBytes : null };
  }

  return queued.some((item) => item.gameId === gameId) ? { progress: null } : undefined;
}

export function formatBytes(bytes: number): string {
  const units = ["B", "KB", "MB", "GB", "TB"];
  let unit = 0;

  while (bytes >= 1024 && unit < units.length - 1) {
    bytes /= 1024;
    unit++;
  }

  return `${bytes.toFixed(unit > 1 ? 1 : 0)} ${units[unit]}`;
}

async function finished(item: InstallItem, installed: boolean, error: string | null) {
  toaster.toast({
    title: item.title,
    body: installed ? "Installed" : error === "Canceled" ? "Install canceled" : (error ?? "Could not install"),
  });

  // Gives the game its shortcut, and puts it in the collection
  if (installed) await refresh(true);
}

/** Follows the installs the backend runs, which go on while the plugin's views are closed */
export function followInstalls(): () => void {
  const onChange = addEventListener<[Installs]>("installs", update);
  const onFinish = addEventListener<[InstallItem, boolean, string | null]>("install_finished", finished);

  getInstalls().then(update, (e) => console.error("[LANCommander] Could not get the installs", e));

  return () => {
    removeEventListener("installs", onChange);
    removeEventListener("install_finished", onFinish);
  };
}
