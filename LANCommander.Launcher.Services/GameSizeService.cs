using System.Collections.Concurrent;
using System.Text.Json;
using LANCommander.SDK;
using LANCommander.SDK.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services
{
    /// <summary>
    /// How large each game's latest archive is, for sorting. The server only tells it for one game at a
    /// time, so the sizes are kept on disk: they're there at once the next time, and while offline.
    /// </summary>
    public class GameSizeService(IServiceScopeFactory scopeFactory, ILogger<GameSizeService> logger)
    {
        private const string FileName = "GameSizes.json";
        private const int MaxConcurrentRequests = 8;

        private static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

        private readonly ConcurrentDictionary<Guid, DateTime> _fetchedOn = new();
        private readonly SemaphoreSlim _refreshLock = new(1, 1);
        private readonly Lazy<ConcurrentDictionary<Guid, long>> _sizes = new(() => Load(logger));

        /// <summary>The archive's size in bytes, or null when it isn't known or the game has no archive.</summary>
        public long? GetSize(Guid gameId)
            => _sizes.Value.TryGetValue(gameId, out var size) && size > 0 ? size : null;

        /// <summary>Asks the server for the sizes that weren't asked for lately. Games that fail keep the size they had.</summary>
        public async Task RefreshAsync(IEnumerable<Guid> gameIds)
        {
            await _refreshLock.WaitAsync();

            try
            {
                var outdated = gameIds
                    .Distinct()
                    .Where(id => !_fetchedOn.TryGetValue(id, out var fetchedOn) || DateTime.UtcNow - fetchedOn > MaxAge)
                    .ToList();

                if (outdated.Count == 0)
                    return;

                using var scope = scopeFactory.CreateScope();
                var gameClient = scope.ServiceProvider.GetRequiredService<GameClient>();

                Exception? failure = null;

                await Parallel.ForEachAsync(outdated, new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentRequests }, async (id, _) =>
                {
                    try
                    {
                        var game = await gameClient.GetAsync(id);

                        if (game == null)
                            return;

                        _sizes.Value[id] = GetLatestArchiveSize(game);
                        _fetchedOn[id] = DateTime.UtcNow;
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                });

                if (failure != null)
                    logger.LogWarning(failure, "Could not get the size of {Count} of {Total} games",
                        outdated.Count(id => !_fetchedOn.ContainsKey(id)), outdated.Count);

                await SaveAsync();
            }
            finally
            {
                _refreshLock.Release();
            }
        }

        /// <summary>The same archive as the game's page shows the download size of</summary>
        internal static long GetLatestArchiveSize(SDK.Models.Game game)
            => game.Archives?.OrderByDescending(a => a.CreatedOn).FirstOrDefault()?.CompressedSize ?? 0;

        private static ConcurrentDictionary<Guid, long> Load(ILogger logger)
        {
            try
            {
                var path = AppPaths.GetConfigPath(FileName);

                if (File.Exists(path))
                    return new(JsonSerializer.Deserialize<Dictionary<Guid, long>>(File.ReadAllText(path)) ?? []);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not read the stored game sizes");
            }

            return new();
        }

        private async Task SaveAsync()
        {
            try
            {
                await File.WriteAllTextAsync(AppPaths.GetConfigPath(FileName), JsonSerializer.Serialize(_sizes.Value.ToDictionary()));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not store the game sizes");
            }
        }
    }
}
