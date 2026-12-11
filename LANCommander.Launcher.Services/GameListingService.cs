using LANCommander.Launcher.Data;
using LANCommander.Launcher.Data.Models;
using LANCommander.Launcher.Models;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Extensions;
using LANCommander.SDK.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services
{
    /// <summary>
    /// Lists every game the user has access to, with what's installed on this computer, for programs that
    /// show the library outside the launcher.
    /// </summary>
    public class GameListingService(
        ILogger<GameListingService> logger,
        DatabaseContext dbContext,
        AuthenticationService authenticationService,
        IConnectionClient connectionClient,
        DepotClient depotClient,
        GameClient gameClient,
        MediaClient mediaClient,
        CollectionAccessService collectionAccessService,
        SettingsProvider<Settings.Settings> settingsProvider) : BaseService(logger)
    {
        public async Task<GameListing> GetAsync()
        {
            var userId = authenticationService.GetUserId();

            var localGames = await dbContext.Games
                .AsNoTracking()
                .AsSplitQuery()
                .Include(g => g.Media)
                .Include(g => g.Libraries)
                .ToListAsync();

            var listing = Build(localGames, userId, await GetDepotGamesAsync(), ToListingMedia);

            listing.InstallDirectories = [.. settingsProvider.CurrentValue.Games.InstallDirectories];

            var installDirectories = localGames.ToDictionary(g => g.Id, g => g.InstallDirectory);

            await Parallel.ForEachAsync(
                listing.Games.Where(g => g.Installed),
                new ParallelOptions { MaxDegreeOfParallelism = 8 },
                async (game, _) => game.Actions = await GetPlayActionsAsync(game.Id, installDirectories[game.Id]));

            return listing;
        }

        /// <summary>From the server, which has every game, or else from the local library</summary>
        public async Task<GameDetails?> GetDetailsAsync(Guid gameId)
        {
            if (connectionClient.IsConnected())
            {
                try
                {
                    var game = await gameClient.GetAsync(gameId);

                    if (game != null)
                    {
                        var visibleCollections = await collectionAccessService.GetVisibleCollectionNamesAsync();

                        return BuildDetails(game.Id, game.Title, game.Description, game.Notes, game.ReleasedOn,
                            game.Developers?.Select(c => c.Name), game.Publishers?.Select(c => c.Name),
                            game.Genres?.Select(g => g.Name), game.Platforms?.Select(p => p.Name),
                            game.Collections?.Select(c => c.Name).Where(n => CollectionAccessService.IsVisible(n, visibleCollections)),
                            game.Media, game.Archives);
                    }
                }
                catch (Exception ex)
                {
                    Logger?.LogWarning(ex, "Could not get game {GameId} from the server, using the local library", gameId);
                }
            }

            var local = await dbContext.Games
                .AsNoTracking()
                .AsSplitQuery()
                .Include(g => g.Media)
                .Include(g => g.Developers)
                .Include(g => g.Publishers)
                .Include(g => g.Genres)
                .Include(g => g.Platforms)
                .Include(g => g.Collections)
                .FirstOrDefaultAsync(g => g.Id == gameId);

            return local == null ? null : BuildDetails(local.Id, local.Title, local.Description, local.Notes, local.ReleasedOn,
                local.Developers?.Select(c => c.Name), local.Publishers?.Select(c => c.Name),
                local.Genres?.Select(g => g.Name), local.Platforms?.Select(p => p.Name),
                // Only those the user may see are kept in the local library
                local.Collections?.Select(c => c.Name),
                local.Media?.Select(m => new SDK.Models.Media
                {
                    Id = m.Id,
                    Name = m.Name,
                    FileId = m.FileId,
                    Crc32 = m.Crc32,
                    MimeType = m.MimeType,
                    Type = m.Type,
                    SortOrder = m.SortOrder,
                }), null);
        }

        private GameDetails BuildDetails(
            Guid id,
            string title,
            string? description,
            string? notes,
            DateTime? releasedOn,
            IEnumerable<string>? developers,
            IEnumerable<string>? publishers,
            IEnumerable<string>? genres,
            IEnumerable<string>? platforms,
            IEnumerable<string>? collections,
            IEnumerable<SDK.Models.Media>? media,
            IEnumerable<SDK.Models.Archive>? archives)
        {
            GameListingMedia? Artwork(MediaType type) =>
                (media ?? []).Where(m => m.Type == type).OrderBy(m => m.SortOrder).Select(ToListingMedia).FirstOrDefault();

            // As the launcher's install dialog counts them
            var archiveList = archives?.ToList();

            static List<string> Names(IEnumerable<string>? names)
                => (names ?? []).Where(n => !String.IsNullOrWhiteSpace(n)).Distinct().ToList();

            return new GameDetails
            {
                Id = id,
                Title = title,
                Description = description,
                Notes = String.IsNullOrWhiteSpace(notes) ? null : notes,
                // The server's default for an unknown date
                ReleasedOn = releasedOn is { Year: > 1 } ? releasedOn : null,
                Developers = Names(developers),
                Publishers = Names(publishers),
                Genres = Names(genres),
                Platforms = Names(platforms),
                Collections = Names(collections),
                Screenshots = (media ?? [])
                    .Where(m => m.Type == MediaType.Screenshot)
                    .OrderBy(m => m.SortOrder)
                    .Select(ToListingMedia)
                    .ToList(),
                // Streamed from the server, so only while connected
                Videos = !connectionClient.HasServerAddress() ? [] : (media ?? [])
                    .Where(m => m.Type == MediaType.Video)
                    .OrderBy(m => m.SortOrder)
                    .Select(m => new GameDetailsVideo { Id = m.Id, Name = m.Name, StreamUrl = mediaClient.GetAbsoluteStreamUrl(m) })
                    .ToList(),
                DownloadSize = archiveList is { Count: > 0 } ? archiveList.Sum(a => a.CompressedSize) : null,
                InstallSize = archiveList is { Count: > 0 } ? archiveList.Sum(a => a.UncompressedSize) : null,
                Cover = Artwork(MediaType.Cover),
                Background = Artwork(MediaType.Background),
                Logo = Artwork(MediaType.Logo),
                Grid = Artwork(MediaType.Grid),
            };
        }

        private async Task<List<GameListingAction>> GetPlayActionsAsync(Guid gameId, string? installDirectory)
        {
            if (String.IsNullOrWhiteSpace(installDirectory))
                return [];

            try
            {
                return GetPlayActions(await gameClient.GetActionsAsync(installDirectory, gameId));
            }
            catch (Exception ex)
            {
                Logger?.LogWarning(ex, "Could not get the actions of game {GameId}", gameId);
                return [];
            }
        }

        /// <summary>The primary actions, which are the ones the launcher's Play button offers</summary>
        internal static List<GameListingAction> GetPlayActions(IEnumerable<SDK.Models.Manifest.Action>? actions)
            => (actions ?? [])
                .Where(a => a.Type == ActionType.Primary && a.Id.HasValue)
                .Select(a => new GameListingAction { Id = a.Id!.Value, Name = a.Name })
                .ToList();

        private async Task<ICollection<SDK.Models.DepotGame>?> GetDepotGamesAsync()
        {
            if (!connectionClient.IsConnected())
                return null;

            try
            {
                return (await depotClient.GetAsync()).Games;
            }
            catch (Exception ex)
            {
                Logger?.LogWarning(ex, "Could not get the games from the server, listing the local library");
                return null;
            }
        }

        /// <param name="depotGames">
        /// The games the server gives the user access to. Null or empty, which can be a failed request,
        /// lists the local library.
        /// </param>
        internal static GameListing Build(
            IEnumerable<Game> localGames,
            Guid userId,
            ICollection<SDK.Models.DepotGame>? depotGames,
            Func<SDK.Models.Media, GameListingMedia> toMedia)
        {
            var online = depotGames is { Count: > 0 };
            var local = localGames.ToDictionary(g => g.Id);
            var items = new List<GameListingItem>();

            foreach (var depotGame in depotGames ?? [])
            {
                if (!depotGame.ShowInLibrary)
                    continue;

                var item = local.TryGetValue(depotGame.Id, out var localGame)
                    ? ToItem(localGame, toMedia)
                    : new GameListingItem { Id = depotGame.Id };

                item.Title = depotGame.Title;
                item.SortTitle = GetSortTitle(depotGame.SortTitle, depotGame.Title);
                item.InLibrary = depotGame.InLibrary;

                // The server's cover may be newer than the one last synced
                if (depotGame.Cover != null)
                    item.Cover = toMedia(depotGame.Cover);

                items.Add(item);
            }

            var listed = items.Select(i => i.Id).ToHashSet();

            // With the server's list at hand, a game missing from it is one the user no longer has access
            // to. What's already installed can still be played, as in the launcher.
            items.AddRange(local.Values
                .Where(g => g.ShowInLibrary
                    && !listed.Contains(g.Id)
                    && g.Libraries.Any(l => l.UserId == userId)
                    && (!online || g.Installed))
                .Select(g =>
                {
                    var item = ToItem(g, toMedia);

                    item.InLibrary = true;

                    return item;
                }));

            return new GameListing
            {
                Online = online,
                Games = items.OrderByTitle(i => i.SortTitle).ToList(),
            };
        }

        private static GameListingItem ToItem(Game game, Func<SDK.Models.Media, GameListingMedia> toMedia)
        {
            GameListingMedia? GetMedia(MediaType type)
            {
                var media = game.Media?
                    .Where(m => m.Type == type)
                    .OrderBy(m => m.SortOrder)
                    .FirstOrDefault();

                return media == null ? null : toMedia(new SDK.Models.Media
                {
                    Id = media.Id,
                    FileId = media.FileId,
                    Crc32 = media.Crc32,
                    MimeType = media.MimeType,
                    Type = media.Type,
                });
            }

            return new GameListingItem
            {
                Id = game.Id,
                Title = game.Title,
                SortTitle = GetSortTitle(game.SortTitle, game.Title),
                Installed = game.Installed,
                UpdateAvailable = game.IsUpdateAvailable(),
                Cover = GetMedia(MediaType.Cover),
                Background = GetMedia(MediaType.Background),
                Logo = GetMedia(MediaType.Logo),
                Grid = GetMedia(MediaType.Grid),
            };
        }

        private static string GetSortTitle(string? sortTitle, string title)
            => String.IsNullOrWhiteSpace(sortTitle) ? title : sortTitle;

        private GameListingMedia ToListingMedia(SDK.Models.Media media)
        {
            var path = mediaClient.GetLocalPath(media);

            return new GameListingMedia
            {
                Id = media.Id,
                Crc32 = media.Crc32,
                MimeType = media.MimeType,
                Path = File.Exists(path) ? path : null,
                ThumbnailUrl = connectionClient.HasServerAddress() ? mediaClient.GetAbsoluteThumbnailUrl(media) : null,
            };
        }
    }
}
