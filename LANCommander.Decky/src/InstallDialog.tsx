import { ConfirmModal, DialogButton, Focusable, ModalRoot, showModal, SteamSpinner, ToggleField } from "@decky/ui";
import { toaster } from "@decky/api";
import { useEffect, useState } from "react";
import { Addon, cancelInstall, Game, GameDetails, getAddons, getDetails, getInstallDirectories, installGame, InstallDirectory } from "./backend";
import { formatBytes, getInstallState } from "./installs";

async function startInstall(game: Game, directory: string, addons: string[] | null) {
  try {
    await installGame(game.id, directory, addons);
  } catch (e) {
    console.error(`[LANCommander] Could not install ${game.title}`, e);
    toaster.toast({ title: game.title, body: String(e).includes("Not enough space") ? "Not enough space" : "Could not start the install" });
  }
}

function InstallDialog({ game, closeModal }: { game: Game; closeModal?: () => void }) {
  const [directories, setDirectories] = useState<InstallDirectory[] | null>(null);
  // Null until known. Without a list of them, the launcher installs the mods for this platform itself.
  const [addons, setAddons] = useState<Addon[] | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [details, setDetails] = useState<GameDetails | null>(null);

  useEffect(() => {
    getInstallDirectories().then(setDirectories, () => setDirectories([]));
    // The sizes, from the details fetched before or else now
    getDetails(game.id, false)
      .then((result) => (result.details?.installSize ? result : getDetails(game.id, true)))
      .then((result) => setDetails(result.details), () => {});
    getAddons(game.id).then(
      (result) => {
        setAddons(result.error ? [] : result.addons);
        setSelected(new Set(result.addons.filter((a) => a.selected).map((a) => a.id)));
      },
      () => setAddons([]),
    );
  }, [game.id]);

  function toggle(addon: Addon, on: boolean) {
    setSelected((current) => {
      const next = new Set(current);

      if (on) next.add(addon.id);
      else next.delete(addon.id);

      return next;
    });
  }

  function install(directory: string) {
    closeModal?.();
    startInstall(game, directory, addons && addons.length > 0 ? [...selected] : null);
  }

  return (
    <ModalRoot closeModal={closeModal}>
      <div style={{ fontSize: "1.4em", fontWeight: "bold", marginBottom: "0.5em" }}>Install {game.title}</div>
      {directories === null || addons === null ? (
        <SteamSpinner />
      ) : directories.length === 0 ? (
        <div>No install folders are set. Add one in the LANCommander launcher's settings.</div>
      ) : (
        <>
          {addons.length > 0 && (
            <div style={{ marginBottom: "1em" }}>
              <div style={{ marginBottom: "0.5em", opacity: 0.7 }}>Mods and expansions to install with it</div>
              {addons.map((addon) => (
                <ToggleField
                  key={addon.id}
                  label={addon.title}
                  description={addon.type}
                  checked={selected.has(addon.id)}
                  onChange={(on) => toggle(addon, on)}
                  bottomSeparator="none"
                />
              ))}
            </div>
          )}
          {details?.downloadSize && details.installSize && (
            <div style={{ marginBottom: "1em" }}>
              Download size {formatBytes(details.downloadSize)} · {formatBytes(details.installSize)} on disk
            </div>
          )}
          <div style={{ marginBottom: "1em", opacity: 0.7 }}>Choose where to install it</div>
          <Focusable style={{ display: "flex", flexDirection: "column", gap: "0.5em" }}>
            {directories.map((directory) => (
              <DialogButton
                key={directory.path}
                // Not started without room for the game
                disabled={directory.free === null || (!!details?.installSize && directory.free < details.installSize)}
                onClick={() => install(directory.path)}
                style={{ display: "flex", justifyContent: "space-between", gap: "1em", textAlign: "left" }}
              >
                <span style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>{directory.path}</span>
                <span style={{ flexShrink: 0, opacity: 0.7 }}>
                  {directory.free === null
                    ? "Not available"
                    : details?.installSize && directory.free < details.installSize
                      ? `Not enough space (${formatBytes(directory.free)} free)`
                      : `${formatBytes(directory.free)} free`}
                </span>
              </DialogButton>
            ))}
          </Focusable>
        </>
      )}
    </ModalRoot>
  );
}

/**
 * Installs the game in the one install folder there is, or asks where to install it when there are several,
 * or which mods to install with it when it has some
 */
async function install(game: Game) {
  const [directories, addons] = await Promise.all([
    getInstallDirectories().catch(() => []),
    getAddons(game.id).then((result) => (result.error ? [] : result.addons), () => []),
  ]);

  if (directories.length === 1 && addons.length === 0) startInstall(game, directories[0].path, null);
  else showModal(<InstallDialog game={game} />);
}

/** Installs the game, or tells how far it has come if it's already being installed */
export function requestInstall(game: Game): void {
  const { current, queued } = getInstallState();

  if (current?.gameId === game.id || queued.some((item) => item.gameId === game.id)) {
    // From the controller, Install while it installs is the way to Cancel
    const done =
      current?.gameId === game.id && current.totalBytes > 0
        ? `${formatBytes(current.bytesDownloaded)} of ${formatBytes(current.totalBytes)} downloaded. `
        : "";

    showModal(
      <ConfirmModal
        strTitle={`Cancel the install of ${game.title}?`}
        strDescription={`${done}What has been downloaded is removed.`}
        strOKButtonText="Cancel Install"
        strCancelButtonText="Keep Installing"
        onOK={() => cancelInstall(game.id)}
      />,
    );
  } else {
    install(game);
  }
}
