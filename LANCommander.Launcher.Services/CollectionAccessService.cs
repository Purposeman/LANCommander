using LANCommander.SDK.Services;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services
{
    /// <summary>
    /// The collections the user may see. With "Restrict Games By Collection" on, the server hides the games
    /// outside the collections of the user's roles, but a game's manifest and the depot still name every
    /// collection the game is in. The games list leaves those out, so the collections named in it are the
    /// ones the user may see.
    /// </summary>
    public class CollectionAccessService(GameClient gameClient, ILogger<CollectionAccessService> logger) : BaseService(logger)
    {
        /// <summary>The names of the collections the user may see, or null when every collection may be shown</summary>
        public async Task<HashSet<string>?> GetVisibleCollectionNamesAsync()
        {
            try
            {
                return GetVisibleCollectionNames(await gameClient.GetAsync());
            }
            catch (Exception ex)
            {
                Logger?.LogWarning(ex, "Could not find out which collections the user may see, showing them all");
                return null;
            }
        }

        /// <summary>
        /// The collections named in the games list. An empty list can be a failed request as well as a user
        /// without games, so it hides nothing. Nor does a list that names no collection at all: a user who
        /// sees games through the collections of their roles would see those collections in it, so the server
        /// didn't send them.
        /// </summary>
        public static HashSet<string>? GetVisibleCollectionNames(IEnumerable<SDK.Models.Game>? games)
        {
            if (games == null || !games.Any())
                return null;

            var names = games
                .Where(g => g.Collections != null)
                .SelectMany(g => g.Collections)
                .Select(c => c.Name)
                .Where(n => !String.IsNullOrEmpty(n))
                .ToHashSet();

            return names.Count > 0 ? names : null;
        }

        /// <summary>Whether a collection may be shown; everything may when <paramref name="visible"/> is null</summary>
        public static bool IsVisible(string? name, ISet<string>? visible) =>
            visible == null || (name != null && visible.Contains(name));
    }
}
