import { ConfirmModal, fakeRenderComponent, findModuleChild, MenuItem, showModal } from "@decky/ui";
import { toaster } from "@decky/api";
import { Game, uninstallGame } from "./backend";
import { findGameId } from "./shortcuts";
import { localize, steamScopes } from "./steam";
import { getState, refresh } from "./store";

// Steam's game menu is drawn by a class its module doesn't export, only a component that gives it the
// window's navigator and instance. Steam built as modules exports neither.
const WRAPPER = /navigator:\w+,instance:\w+,\.\.\.\w+\}\)/;

const isMenuClass = (value: any) => typeof value === "function" && !!value.prototype?.BuildManageSubmenu;

function findMenuClass(): any {
  // Steam built as modules has the class among its variables
  for (const scope of steamScopes()) {
    const menu = Object.values(scope).find(isMenuClass);

    if (menu) return menu;
  }

  const wrapper = findModuleChild((module: any) => {
    if (!module || typeof module !== "object") return undefined;

    return Object.values(module).find((value) => typeof value === "function" && WRAPPER.test(String(value)));
  });

  if (!wrapper) return null;

  const menu = fakeRenderComponent(() => wrapper({}))?.type;

  return isMenuClass(menu) ? menu : null;
}

function uninstall(game: Game) {
  showModal(
    <ConfirmModal
      strTitle={`${localize("#UninstallDialog_Title", "Uninstall")} ${game.title}`}
      strDescription="Its files are removed from this computer. Its saves on the server are kept."
      strOKButtonText={localize("#UninstallDialog_Uninstall", "Uninstall")}
      bDestructiveWarning
      onOK={async () => {
        toaster.toast({ title: game.title, body: "Uninstalling…" });

        const result = await uninstallGame(game.id);

        toaster.toast({ title: game.title, body: result.error ?? "Uninstalled" });

        // Marks it not installed, and takes it out of the collection
        await refresh(true);
      }}
    />,
  );
}

/**
 * Adds Uninstall to Manage in Steam's menu for the plugin's installed games, as Steam has for its own. It
 * patches the method that builds the submenu, which runs at every render, unlike the render of the menu,
 * which MobX keeps from the first time.
 */
export function addUninstallToMenu(): () => void {
  const menu = findMenuClass();

  if (!menu) {
    console.warn("[LANCommander] Steam's game menu wasn't found, so Uninstall can't be added to it");
    return () => {};
  }

  const original = menu.prototype.BuildManageSubmenu;

  const replacement = function (this: any, ...args: unknown[]) {
    const submenu = original.apply(this, args);

    try {
      const gameId = findGameId(this.props?.overview?.appid);
      const game = gameId ? getState().listing?.games.find((g) => g.id === gameId) : undefined;

      if (game?.installed && Array.isArray(submenu?.props?.children)) {
        submenu.props.children.push(
          <MenuItem key="lancommander-uninstall" onSelected={() => uninstall(game)}>
            {localize("#GameAction_Uninstall", "Uninstall")}
          </MenuItem>,
        );
      }
    } catch (e) {
      console.error("[LANCommander] Could not add Uninstall to the menu", e);
    }

    return submenu;
  };

  menu.prototype.BuildManageSubmenu = replacement;

  return () => {
    // Unless another plugin has replaced it since
    if (menu.prototype.BuildManageSubmenu === replacement) menu.prototype.BuildManageSubmenu = original;
  };
}
