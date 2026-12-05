import { FooterLegendProps, Menu, MenuItem, ModalRoot, showContextMenu, showModal, ToggleField } from "@decky/ui";
import { cancelInstall, Game } from "./backend";
import { showInstallDialog } from "./InstallDialog";
import { getInstallState, installOf } from "./installs";
import { play } from "./launch";
import { getShortcutAppId } from "./shortcuts";
import { localize, runShortcut } from "./steam";
import { refresh } from "./store";
import { Filter, getSort, setFilter, setSort, SortOrder, useView } from "./view";

const SORT_ORDERS: [SortOrder, () => string][] = [
  ["title", () => localize("#Library_SortByAlphabetical", "Alphabetical")],
  ["lastPlayed", () => localize("#Library_SortByLastPlayed", "Last Played")],
  ["installed", () => "Installed First"],
];

const FILTERS: [Filter, string][] = [
  ["installed", "Installed"],
  ["notInstalled", "Not installed"],
  ["inLibrary", "In my LANCommander library"],
  ["updateAvailable", "Update available"],
];

const sortLabel = () => localize("#Library_SortCollectionBy", "Sort By");

function showSortMenu(target?: EventTarget | null) {
  showContextMenu(
    <Menu label={sortLabel()}>
      {SORT_ORDERS.map(([order, label]) => (
        <MenuItem key={order} selected={order === getSort()} onSelected={() => setSort(order)}>
          {label()}
        </MenuItem>
      ))}
    </Menu>,
    target ?? undefined,
  );
}

function FilterDialog({ closeModal }: { closeModal?: () => void }) {
  const { filters } = useView();

  return (
    <ModalRoot closeModal={closeModal}>
      <div style={{ fontSize: "1.4em", fontWeight: "bold", marginBottom: "1em" }}>
        {localize("#Library_FilterCollectionTitle", "Library Filters")}
      </div>
      {FILTERS.map(([filter, label]) => (
        <ToggleField
          key={filter}
          label={label}
          checked={filters.includes(filter)}
          onChange={(on) => setFilter(filter, on)}
        />
      ))}
    </ModalRoot>
  );
}

/** The buttons of the whole tab, the same as in Steam's own */
export const tabActions = (): FooterLegendProps => ({
  onSecondaryButton: () => void showModal(<FilterDialog />),
  onSecondaryActionDescription: localize("#Library_FilteredBy_None", "Filter"),
  onOptionsButton: (e) => showSortMenu(e?.currentTarget),
  onOptionsActionDescription: sortLabel(),
});

function showGameMenu(game: Game, target?: EventTarget | null) {
  const appId = game.installed ? getShortcutAppId(game.id) : undefined;

  showContextMenu(
    <Menu label={game.title}>
      {appId !== undefined &&
        (game.actions.length > 1 ? (
          game.actions.map((action) => (
            <MenuItem key={action.id} onSelected={() => play(game, appId, action)}>
              Play: {action.name}
            </MenuItem>
          ))
        ) : (
          <MenuItem onSelected={() => runShortcut(appId)}>Play</MenuItem>
        ))}
      {installOf(getInstallState(), game.id) ? (
        <MenuItem onSelected={() => cancelInstall(game.id)}>Cancel Install</MenuItem>
      ) : (
        !game.installed && <MenuItem onSelected={() => showInstallDialog(game)}>Install…</MenuItem>
      )}
      <MenuItem onSelected={() => refresh(true)}>Refresh Games</MenuItem>
    </Menu>,
    target ?? undefined,
  );
}

export const gameActions = (game: Game): FooterLegendProps => ({
  onMenuButton: (e) => showGameMenu(game, e?.currentTarget),
  onMenuActionDescription: localize("#ActionButtonLabelContextMenu", "Options"),
});
