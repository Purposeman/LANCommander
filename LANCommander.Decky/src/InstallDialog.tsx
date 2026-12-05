import { DialogButton, Focusable, ModalRoot, showModal, SteamSpinner } from "@decky/ui";
import { toaster } from "@decky/api";
import { useEffect, useState } from "react";
import { Game, getInstallDirectories, installGame, InstallDirectory } from "./backend";
import { formatBytes } from "./installs";

function InstallDialog({ game, closeModal }: { game: Game; closeModal?: () => void }) {
  const [directories, setDirectories] = useState<InstallDirectory[] | null>(null);

  useEffect(() => {
    getInstallDirectories().then(setDirectories, () => setDirectories([]));
  }, []);

  async function install(directory: string) {
    closeModal?.();

    try {
      await installGame(game.id, directory);
    } catch (e) {
      console.error(`[LANCommander] Could not install ${game.title}`, e);
      toaster.toast({ title: game.title, body: "Could not start the install" });
    }
  }

  return (
    <ModalRoot closeModal={closeModal}>
      <div style={{ fontSize: "1.4em", fontWeight: "bold", marginBottom: "0.5em" }}>Install {game.title}</div>
      {directories === null ? (
        <SteamSpinner />
      ) : directories.length === 0 ? (
        <div>No install folders are set. Add one in the LANCommander launcher's settings.</div>
      ) : (
        <>
          <div style={{ marginBottom: "1em", opacity: 0.7 }}>Choose where to install it</div>
          <Focusable style={{ display: "flex", flexDirection: "column", gap: "0.5em" }}>
            {directories.map((directory) => (
              <DialogButton
                key={directory.path}
                disabled={directory.free === null}
                onClick={() => install(directory.path)}
                style={{ display: "flex", justifyContent: "space-between", gap: "1em", textAlign: "left" }}
              >
                <span style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>{directory.path}</span>
                <span style={{ flexShrink: 0, opacity: 0.7 }}>
                  {directory.free === null ? "Not available" : `${formatBytes(directory.free)} free`}
                </span>
              </DialogButton>
            ))}
          </Focusable>
        </>
      )}
    </ModalRoot>
  );
}

export const showInstallDialog = (game: Game) => void showModal(<InstallDialog game={game} />);
