import { definePlugin } from "@decky/api";
import { staticClasses } from "@decky/ui";
import { FaNetworkWired } from "react-icons/fa";
import { findCollectionTile } from "./collectionTile";
import { addGameInfo } from "./GamePage";
import { installFromSteam } from "./installHook";
import { followInstalls } from "./installs";
import { askForActionOnLaunch } from "./launch";
import { addLibraryTab } from "./libraryPatch";
import { addUninstallToMenu } from "./menuPatch";
import { askForSaveOnLaunch } from "./savePrompt";
import { SettingsPanel } from "./SettingsPanel";
import { keepInstallState } from "./overview";
import { followMetascores, loadShortcuts } from "./shortcuts";
import { load, refresh } from "./store";

async function start() {
  findCollectionTile();

  // Without knowing the shortcuts there are, a refresh would make them all again
  await loadShortcuts();
  await load();
  await refresh();
}

export default definePlugin(() => {
  const removeTab = addLibraryTab();
  const stopAsking = askForActionOnLaunch();
  const stopFollowing = followInstalls();
  const stopKeeping = keepInstallState();
  const stopFollowingScores = followMetascores();
  const stopInstalling = installFromSteam();
  const removeInfo = addGameInfo();
  const removeUninstall = addUninstallToMenu();
  const stopAskingForSaves = askForSaveOnLaunch();

  start().catch((e) => console.error("[LANCommander] Could not start", e));

  return {
    name: "LANCommander",
    titleView: <div className={staticClasses.Title}>LANCommander</div>,
    content: <SettingsPanel />,
    icon: <FaNetworkWired />,
    onDismount() {
      stopAskingForSaves();
      removeUninstall();
      removeInfo();
      stopInstalling();
      stopFollowingScores();
      stopKeeping();
      stopFollowing();
      stopAsking();
      removeTab();
    },
  };
});
