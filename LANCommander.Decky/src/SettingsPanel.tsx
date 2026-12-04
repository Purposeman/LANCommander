import { FileSelectionType, openFilePicker } from "@decky/api";
import { ButtonItem, Field, PanelSection, PanelSectionRow } from "@decky/ui";
import { useEffect, useState } from "react";
import { getSettings, setPath, Settings } from "./backend";
import { refresh, useStore } from "./store";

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
