// The games of the plugin's library tab, as one of Steam's own collections so Steam's grid can show them.
// It isn't saved, so it's in no list of collections.

const store = () => (window as any).collectionStore;

let collection: any = null;
let appIds: number[] = [];

export function getTabCollection(): any {
  if (!collection) {
    // The class of Steam's simplest collections, which hold the apps they're given
    const Collection = store()?.GetCollection("type-games")?.constructor;

    if (!Collection) return null;

    collection = new Collection("lancommander", "LANCommander");
    collection.SetApps(appIds);
  }

  return collection;
}

export function setTabApps(ids: number[]): void {
  appIds = ids;
  collection?.SetApps(ids);
}
