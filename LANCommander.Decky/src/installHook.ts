import { requestInstall } from "./InstallDialog";
import { findGameId } from "./shortcuts";
import { getState } from "./store";

const installs = () => (window as any).SteamClient.Installs;

/**
 * Steam's Install button and menu item open its install wizard, which knows nothing of shortcuts. For the
 * plugin's games, the plugin's own install opens instead.
 */
export function installFromSteam(): () => void {
  const original = installs().OpenInstallWizard;

  const replacement = function (this: unknown, appIds: number[], ...rest: unknown[]) {
    const games = (appIds ?? [])
      .map((appId) => findGameId(appId))
      .map((gameId) => gameId && getState().listing?.games.find((game) => game.id === gameId))
      .filter((game) => !!game);

    if (!games.length) return original.call(this, appIds, ...rest);

    const others = appIds.filter((appId) => !findGameId(appId));

    if (others.length) original.call(this, others, ...rest);

    // One at a time, as each asks where to install it
    games.forEach((game) => requestInstall(game));
  };

  installs().OpenInstallWizard = replacement;

  return () => {
    // Unless another plugin has replaced it since
    if (installs().OpenInstallWizard === replacement) installs().OpenInstallWizard = original;
  };
}
