using LANCommander.SDK.Helpers;
using LANCommander.SDK.Services;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services
{
    /// <summary>
    /// Finds LANCommander games already installed in the install directories, e.g. a disk or SD card
    /// moved from another computer, and marks them as installed without downloading anything.
    /// </summary>
    public class InstalledGameScanner(
        ILogger<InstalledGameScanner> logger,
        GameService gameService,
        ImportService importService,
        LibraryService libraryService)
    {
        /// <summary>A game install found on disk: the game's folder and its manifest.</summary>
        public record FoundInstall(string InstallDirectory, SDK.Models.Manifest.Game Manifest);

        /// <summary>
        /// Marks the games installed in <paramref name="installDirectories"/> as installed. Games that
        /// aren't in the library are imported and added to it, unless <paramref name="offline"/>.
        /// </summary>
        /// <returns>How many games were changed.</returns>
        public async Task<int> ScanAsync(IEnumerable<string> installDirectories, bool offline)
        {
            var changed = 0;

            foreach (var found in FindInstalls(installDirectories))
            {
                try
                {
                    if (await ApplyAsync(found, offline))
                        changed++;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Could not mark the game {GameId} in {InstallDirectory} as installed",
                        found.Manifest.Id, found.InstallDirectory);
                }
            }

            if (changed > 0)
                logger.LogInformation("Marked {Count} game(s) found in the install directories as installed", changed);

            return changed;
        }

        /// <summary>
        /// Game installs directly below each install directory: folders with a game manifest in
        /// .lancommander/&lt;game id&gt;/. Addons, which share their game's folder, come after it.
        /// </summary>
        internal IEnumerable<FoundInstall> FindInstalls(IEnumerable<string> installDirectories)
        {
            var found = new List<FoundInstall>();

            foreach (var root in installDirectories.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct())
            {
                if (!Directory.Exists(root))
                    continue;

                IEnumerable<string> gameDirectories;

                try
                {
                    gameDirectories = Directory.EnumerateDirectories(root).ToList();
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not list the install directory {InstallDirectory}", root);
                    continue;
                }

                foreach (var gameDirectory in gameDirectories)
                {
                    var metadataDirectory = Path.Combine(gameDirectory, ".lancommander");

                    if (!Directory.Exists(metadataDirectory))
                        continue;

                    foreach (var idDirectory in Directory.EnumerateDirectories(metadataDirectory))
                    {
                        if (!Guid.TryParse(Path.GetFileName(idDirectory), out var id)
                            || !ManifestHelper.Exists(gameDirectory, id))
                            continue;

                        try
                        {
                            var manifest = ManifestHelper.Read<SDK.Models.Manifest.Game>(gameDirectory, id);

                            // Redistributables keep their manifests here too; theirs don't name a game
                            if (manifest == null || manifest.Id != id || string.IsNullOrWhiteSpace(manifest.Title))
                                continue;

                            found.Add(new FoundInstall(gameDirectory, manifest));
                        }
                        catch (Exception ex)
                        {
                            logger.LogDebug(ex, "Skipping unreadable manifest {Id} in {InstallDirectory}", id, gameDirectory);
                        }
                    }
                }
            }

            return found.OrderBy(f => f.Manifest.BaseGameId == Guid.Empty ? 0 : 1);
        }

        private async Task<bool> ApplyAsync(FoundInstall found, bool offline)
        {
            var id = found.Manifest.Id;
            var isAddon = found.Manifest.BaseGameId != Guid.Empty;
            var localGame = await gameService.GetAsync(id);

            if (localGame is { Installed: true } && !string.IsNullOrWhiteSpace(localGame.InstallDirectory))
            {
                if (SamePath(localGame.InstallDirectory, found.InstallDirectory))
                    return false;

                // Installed in two places: leave it where the launcher has it
                if (Directory.Exists(localGame.InstallDirectory))
                    return false;

                logger.LogInformation("Game {Title} moved from {OldDirectory} to {NewDirectory}",
                    localGame.Title, localGame.InstallDirectory, found.InstallDirectory);

                localGame.InstallDirectory = found.InstallDirectory;

                await gameService.UpdateAsync(localGame);

                return true;
            }

            if (offline && localGame == null)
                return false;

            // Addons show up under their game, so only games go into the library
            if (!offline && !isAddon && !await libraryService.IsInLibraryAsync(id))
            {
                logger.LogInformation("Adding {Title} found in {InstallDirectory} to the library",
                    found.Manifest.Title, found.InstallDirectory);

                await importService.ImportGameAsync(id);
                await libraryService.AddToLibraryAsync(id);
            }
            else if (localGame == null && !offline)
            {
                await importService.ImportGameAsync(id);
            }

            localGame = await gameService.GetAsync(id);

            if (localGame == null)
                return false;

            localGame.InstallDirectory = found.InstallDirectory;
            localGame.Installed = true;
            localGame.InstalledOn ??= DateTime.Now;

            if (!string.IsNullOrWhiteSpace(found.Manifest.Version))
                localGame.InstalledVersion = found.Manifest.Version;

            var installedVersionId = GameClient.GetInstalledVersionId(found.InstallDirectory, id);

            if (installedVersionId != null)
                localGame.InstalledVersionId = installedVersionId;

            // An install on the offered version takes that version's own label, as after an install
            if (installedVersionId != null
                && installedVersionId == localGame.LatestVersionId
                && !string.IsNullOrWhiteSpace(localGame.LatestVersion))
                localGame.InstalledVersion = localGame.LatestVersion;

            await gameService.UpdateAsync(localGame);

            logger.LogInformation("Marked {Title} in {InstallDirectory} as installed", localGame.Title, found.InstallDirectory);

            return true;
        }

        private static bool SamePath(string a, string b)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            return string.Equals(Normalize(a), Normalize(b), comparison);

            static string Normalize(string path) =>
                Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
