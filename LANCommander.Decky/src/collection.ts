import { getOverview } from "./steam";

const NAME = "LANCommander";

const store = () => (window as any).collectionStore;

// Steam deletes others of the same name when it saves a new one, and doesn't tell case apart
const find = () => store().GetUserCollectionsByName(NAME)[0];

/** Adds games to the Steam collection, which is made if needed. Others in it are left alone. */
export async function addToCollection(appIds: number[]): Promise<void> {
  // Not read yet, so one that exists would seem to be missing
  if (!store()?.collectionsFromStorage) return;

  const collection = find();
  const missing = appIds.map(getOverview).filter((app) => app && !collection?.apps.has(app.appid));

  if (!missing.length) return;

  if (collection) {
    collection.AsDragDropCollection()?.AddApps(missing);
  } else {
    await store().NewUnsavedCollection(NAME, undefined, missing).Save();
  }
}

export function removeFromCollection(appId: number): void {
  if (!store()?.collectionsFromStorage) return;

  const collection = find();
  const app = getOverview(appId);

  if (app && collection?.apps.has(appId)) collection.AsDragDropCollection()?.RemoveApps([app]);
}
