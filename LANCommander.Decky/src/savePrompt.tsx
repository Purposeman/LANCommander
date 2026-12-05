import { addEventListener, removeEventListener } from "@decky/api";
import { ConfirmModal, showModal } from "@decky/ui";
import { answerSavePrompt, getSavePrompts, SavePrompt, savePromptShown } from "./backend";

// The games whose question is showing, so it isn't shown twice
const showing = new Set<string>();

function formatDate(date: string): string {
  return new Date(date).toLocaleString(undefined, { dateStyle: "short", timeStyle: "short" });
}

function describe(prompt: SavePrompt): string {
  const localSave = prompt.localFilesModifiedOn
    ? `a save last changed ${formatDate(prompt.localFilesModifiedOn)}`
    : "a different save";

  const lastSynced = prompt.localSaveCreatedOn
    ? `This computer last synced the server's save from ${formatDate(prompt.localSaveCreatedOn)}.`
    : "This computer hasn't synced a save with the server.";

  return (
    `The server has a save of ${prompt.gameTitle} from ${formatDate(prompt.latestSaveCreatedOn)}, ` +
    `but this computer has ${localSave}. ${lastSynced} ` +
    "Use the save from the server? It replaces the save on this computer. " +
    "If you keep the save on this computer instead, it's uploaded when you quit the game, " +
    "and the server's save stays under Saves on the game's page."
  );
}

function show(prompt: SavePrompt) {
  if (showing.has(prompt.gameId)) return;

  showing.add(prompt.gameId);

  const answer = (useServer: boolean) => {
    showing.delete(prompt.gameId);
    answerSavePrompt(prompt.gameId, useServer).catch((e) => console.error("[LANCommander] Could not answer", e));
  };

  showModal(
    <ConfirmModal
      strTitle="Different Save on Server"
      strDescription={describe(prompt)}
      strOKButtonText="Use Server Save"
      strCancelButtonText="Keep This Computer's Save"
      onOK={() => answer(true)}
      // Closing it keeps the save on this computer, as in the launcher
      onCancel={() => answer(false)}
    />,
  );

  // The launcher waits for the answer once it knows the question is shown
  savePromptShown(prompt.gameId).catch((e) => console.error("[LANCommander] Could not show the question", e));
}

/** Asks which save to use whenever the launcher wants to know, as a game is started */
export function askForSaveOnLaunch(): () => void {
  const listener = addEventListener<[SavePrompt]>("save_prompt", show);

  getSavePrompts().then((prompts) => prompts.forEach(show), () => undefined);

  return () => removeEventListener("save_prompt", listener);
}
