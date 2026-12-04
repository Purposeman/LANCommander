import { DialogButton, Focusable, ModalRoot, showModal } from "@decky/ui";
import { toaster } from "@decky/api";
import { chooseAction, Game, GameAction } from "./backend";
import { findGameId } from "./shortcuts";
import { apps, runShortcut, toAppId } from "./steam";
import { getState } from "./store";

// Shortcuts whose next start has been chosen, and isn't to be asked about again
const chosen = new Set<number>();

function ActionDialog({
  game,
  onChoose,
  closeModal,
}: {
  game: Game;
  onChoose: (action: GameAction) => void;
  closeModal?: () => void;
}) {
  return (
    <ModalRoot closeModal={closeModal}>
      <div style={{ fontSize: "1.4em", fontWeight: "bold", marginBottom: "1em" }}>Play {game.title}</div>
      <Focusable style={{ display: "flex", flexDirection: "column", gap: "0.5em" }}>
        {game.actions.map((action) => (
          <DialogButton
            key={action.id}
            onClick={() => {
              closeModal?.();
              onChoose(action);
            }}
          >
            {action.name}
          </DialogButton>
        ))}
      </Focusable>
    </ModalRoot>
  );
}

export async function play(game: Game, appId: number, action: GameAction) {
  try {
    await chooseAction(game.id, action.id);

    chosen.add(appId);
    runShortcut(appId);
  } catch (e) {
    console.error(`[LANCommander] Could not start ${game.title}`, e);
    toaster.toast({ title: "LANCommander", body: `Could not start ${game.title}` });
  }
}

/**
 * Asks which way to play a game that has several, wherever in Steam it's started from: the start is
 * stopped, and made again once the player has chosen.
 */
export function askForActionOnLaunch(): () => void {
  const registration = apps().RegisterForGameActionStart((gameActionId: number, steamGameId: string, type: string) => {
    if (type !== "LaunchApp") return;

    const appId = toAppId(steamGameId);

    if (chosen.delete(appId)) return;

    const gameId = findGameId(appId);
    const game = gameId && getState().listing?.games.find((g) => g.id === gameId);

    if (!game || game.actions.length < 2) return;

    apps().CancelGameAction(gameActionId);
    showModal(<ActionDialog game={game} onChoose={(action) => play(game, appId, action)} />);
  });

  return () => registration.unregister();
}
