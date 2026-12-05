import { FileSelectionType, openFilePicker } from "@decky/api";
import { ButtonItem, Field, PanelSection, PanelSectionRow, ProgressBarWithInfo } from "@decky/ui";
import { useEffect, useState } from "react";
import { cancelInstall, getSettings, setPath, Settings } from "./backend";
import { formatBytes, useInstalls } from "./installs";
import { refresh, useStore } from "./store";

const STATUSES: Record<string, string> = {
  Starting: "Starting",
  Downloading: "Downloading",
  VerifyingFiles: "Verifying files",
  InstallingRedistributables: "Installing redistributables",
  InstallingMods: "Installing mods",
  InstallingExpansions: "Installing expansions",
  InstallingAddons: "Installing add-ons",
};

function Downloads() {
  const { current, queued } = useInstalls();

  if (!current && !queued.length) return null;

  return (
    <PanelSection title="Downloads">
      {current && (
        <>
          <PanelSectionRow>
            <ProgressBarWithInfo
              label={current.title}
              nProgress={current.totalBytes > 0 ? (current.bytesDownloaded / current.totalBytes) * 100 : undefined}
              indeterminate={current.totalBytes === 0}
              sOperationText={[
                STATUSES[current.status] ?? current.status,
                current.totalBytes > 0 && `${formatBytes(current.bytesDownloaded)} of ${formatBytes(current.totalBytes)}`,
                current.transferSpeed > 0 && `${formatBytes(current.transferSpeed)}/s`,
              ]
                .filter(Boolean)
                .join(" · ")}
            />
          </PanelSectionRow>
          <PanelSectionRow>
            <ButtonItem layout="below" onClick={() => cancelInstall(current.gameId)}>
              Cancel
            </ButtonItem>
          </PanelSectionRow>
        </>
      )}
      {queued.map((item) => (
        <PanelSectionRow key={item.gameId}>
          <ButtonItem layout="below" label={item.title} description="Waiting" onClick={() => cancelInstall(item.gameId)}>
            Remove
          </ButtonItem>
        </PanelSectionRow>
      ))}
    </PanelSection>
  );
}

export function SettingsPanel() {
  const { listing, error, refreshing } = useStore();
  const [settings, setSettings] = useState<Settings | null>(null);

  useEffect(() => {
    getSettings().then(setSettings);
  }, []);

  async function choose(name: "launcher" | "dataDir") {
    if (!settings) return;

    const isFile = name === "launcher";
    const start = settings[name]?.replace(/\/[^/]*$/, "") ?? settings.home;

    try {
      const picked = await openFilePicker(
        isFile ? FileSelectionType.FILE : FileSelectionType.FOLDER,
        start,
        isFile,
        true,
        undefined,
        undefined,
        true,
        true,
      );

      setSettings(await setPath(name, picked.realpath));
      await refresh(true);
    } catch {
      // Closed without choosing
    }
  }

  const installed = listing?.games.filter((game) => game.installed).length ?? 0;

  return (
    <>
      <Downloads />
      <PanelSection title="Games">
        <PanelSectionRow>
          <Field label={`${listing?.games.length ?? 0} games, ${installed} installed`} description={error} />
        </PanelSectionRow>
        <PanelSectionRow>
          <ButtonItem layout="below" disabled={refreshing} onClick={() => refresh(true)}>
            {refreshing ? "Refreshing…" : "Refresh"}
          </ButtonItem>
        </PanelSectionRow>
      </PanelSection>
      <PanelSection title="Launcher">
        <PanelSectionRow>
          <ButtonItem layout="below" label="Program" description={settings?.launcher ?? "Not found"} onClick={() => choose("launcher")}>
            Choose File
          </ButtonItem>
        </PanelSectionRow>
        <PanelSectionRow>
          <ButtonItem layout="below" label="Data folder" description={settings?.dataDir ?? "Not found"} onClick={() => choose("dataDir")}>
            Choose Folder
          </ButtonItem>
        </PanelSectionRow>
      </PanelSection>
    </>
  );
}
