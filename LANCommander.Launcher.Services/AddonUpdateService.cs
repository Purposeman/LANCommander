using LANCommander.SDK.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Game = LANCommander.Launcher.Data.Models.Game;

namespace LANCommander.Launcher.Services
{
    /// <summary>What a game's installed mods look like on the server</summary>
    /// <param name="Installed">The installed mods, as the server has them now</param>
    /// <param name="Outdated">The installed mods whose newest archive on the server isn't the one installed</param>
    /// <param name="Tools">The installed tools, as the server has them, so an update keeps them</param>
    public record AddonUpdates(SDK.Models.Game[] Installed, SDK.Models.Game[] Outdated, SDK.Models.Tool[] Tools)
    {
        public static readonly AddonUpdates None = new([], [], []);

        public bool Any => Outdated.Length > 0;
    }

    /// <summary>
    /// Finds installed mods and expansions that have a newer archive on the server, and installs it. A mod
    /// records the version of the archive it was installed from; the server's newest archive having another
    /// version is an update. The update installs the game's mods again, in the order the launcher installs
    /// them, so one that overwrites another's files still wins.
    /// </summary>
    public class AddonUpdateService(
        ILogger<AddonUpdateService> logger,
        GameService gameService,
        ToolService toolService,
        GameClient gameClient,
        InstallService installService) : BaseService(logger)
    {
        /// <summary>
        /// Asks the server for the game's mods and compares the installed ones with it. A game with automatic
        /// updates off stays as it is, mods included.
        /// </summary>
        public async Task<AddonUpdates> CheckAsync(Game game)
        {
            if (!game.Installed || !game.AutoUpdate || string.IsNullOrWhiteSpace(game.InstallDirectory))
                return AddonUpdates.None;

            var remoteAddons = (await gameClient.GetAddonsAsync(game.Id))?.ToArray() ?? [];

            if (remoteAddons.Length == 0)
                return AddonUpdates.None;

            var remoteIds = remoteAddons.Select(a => a.Id).ToArray();

            // Mods are games of their own in the library, installed into the base game's folder
            var localAddons = await gameService
                .Query(g => remoteIds.Contains(g.Id) && g.Installed)
                .AsNoTracking()
                .ToListAsync();

            if (localAddons.Count == 0)
                return AddonUpdates.None;

            var installed = remoteAddons.Where(a => localAddons.Any(l => l.Id == a.Id)).ToArray();

            var outdated = installed
                .Where(remote =>
                {
                    var local = localAddons.First(l => l.Id == remote.Id);
                    var latest = LatestArchiveVersion(remote);

                    return !string.IsNullOrWhiteSpace(latest) && latest != local.InstalledVersion;
                })
                .ToArray();

            foreach (var addon in outdated)
            {
                Logger?.LogInformation("Mod {AddonTitle} ({AddonId}) of {GameTitle} has an update: {InstalledVersion} → {LatestVersion}",
                    addon.Title, addon.Id, game.Title,
                    localAddons.First(l => l.Id == addon.Id).InstalledVersion ?? "unknown",
                    LatestArchiveVersion(addon));
            }

            if (outdated.Length == 0)
                return new AddonUpdates(installed, [], []);

            return new AddonUpdates(installed, outdated, await GetInstalledToolsAsync(game));
        }

        /// <summary>
        /// Queues the game to install its mods again, keeping the mods and tools it has. The launcher's own
        /// Modify does the same. Returns false when there was nothing to update.
        /// </summary>
        public async Task<bool> QueueAsync(Game game, AddonUpdates updates, bool waitForInstall = false)
        {
            if (!updates.Any || installService.IsActive(game.Id))
                return false;

            Logger?.LogInformation("Queuing {GameTitle} ({GameId}) to update mods: {Addons}",
                game.Title, game.Id, string.Join(", ", updates.Outdated.Select(a => a.Title)));

            // The folder the game is in, not the game's own, as Modify passes it
            var root = Path.GetDirectoryName(game.InstallDirectory!.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                ?? game.InstallDirectory;

            await installService.Add(
                game,
                root,
                updates.Installed,
                updates.Tools.Length > 0 ? updates.Tools : null,
                waitForInstall: waitForInstall);

            return true;
        }

        /// <summary>The version the launcher records for a mod when it installs it: that of its newest archive</summary>
        public static string? LatestArchiveVersion(SDK.Models.Game addon)
            => addon.Archives?.OrderByDescending(a => a.CreatedOn).FirstOrDefault()?.Version;

        /// <summary>The tools installed for the game, which an update of its mods would otherwise remove</summary>
        private async Task<SDK.Models.Tool[]> GetInstalledToolsAsync(Game game)
        {
            var installedIds = (await toolService.GetInstalledToolsForGameAsync(game.Id))
                .Select(gt => gt.ToolId)
                .ToHashSet();

            if (installedIds.Count == 0)
                return [];

            var remoteTools = await gameClient.GetToolsAsync(game.Id) ?? [];

            return remoteTools.Where(t => installedIds.Contains(t.Id)).ToArray();
        }
    }
}
