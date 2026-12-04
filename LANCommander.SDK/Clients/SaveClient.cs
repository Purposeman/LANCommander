using LANCommander.SDK.Extensions;
using LANCommander.SDK.Helpers;
using LANCommander.SDK.Models;
using LANCommander.SDK.PowerShell;
using Microsoft.Extensions.Logging;
using SharpCompress.Common;
using SharpCompress.Readers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using LANCommander.SDK.Abstractions;
using LANCommander.SDK.Factories;
using LANCommander.SDK.Utilities;
using Action = System.Action;

// Some terms for this file since they're probably going to be needed in the future:
// Local path - The full path of the file/directory on the local disk. No variables used, just the raw path for current machine
// Actual path - The path where the entries should be extracted to, before expanding environemnt variables.
// Archive path - The path of where the entries are located in the ZIP
//
// Other notes:
// - Entries in the ZIP are separated by save path ID to avoid collision

namespace LANCommander.SDK.Services
{
    public class SaveClient(
        ApiRequestFactory apiRequestFactory,
        ISettingsProvider settingsProvider,
        PowerShellScriptFactory powerShellScriptFactory,
        ILogger<SaveClient> logger)
    {
        public delegate void OnDownloadProgressHandler(DownloadProgressChangedEventArgs e);
        public event OnDownloadProgressHandler OnDownloadProgress;

        public delegate void OnDownloadCompleteHandler();
        public event OnDownloadCompleteHandler OnDownloadComplete;

        private async Task<FileInfo> DownloadAsync(Guid id, Action<DownloadProgressChangedEventArgs> progressHandler, Action completeHandler)
        {
            var destination = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            
            return await apiRequestFactory
                .Create()
                .UseAuthenticationToken()
                .UseVersioning()
                .UseRoute($"/api/Saves/{id}/Download")
                .OnProgress(progressHandler)
                .OnComplete(completeHandler)
                .DownloadAsync(destination);
        }

        public async Task<FileInfo> DownloadLatestAsync(Guid gameId, Action<DownloadProgressChangedEventArgs> progressHandler, Action completeHandler)
        {
            var destination = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            
            return await apiRequestFactory
                .Create()
                .UseAuthenticationToken()
                .UseVersioning()
                .UseRoute($"/api/Saves/Game/{gameId}/Latest/Download")
                .OnProgress(progressHandler)
                .OnComplete(completeHandler)
                .DownloadAsync(destination); 
        }

        public async Task<IEnumerable<GameSave>> GetAsync(Guid gameId)
        {
            return await apiRequestFactory
                .Create()
                .UseAuthenticationToken()
                .UseVersioning()
                .UseRoute($"/api/Saves/Game/{gameId}")
                .GetAsync<IEnumerable<GameSave>>();
        }

        public async Task<GameSave> GetLatestAsync(Guid gameId)
        {
            return await apiRequestFactory
                .Create()
                .UseAuthenticationToken()
                .UseVersioning()
                .UseRoute($"/api/Saves/Game/{gameId}/Latest")
                .GetAsync<GameSave>();
        }

        public async Task DownloadAsync(string installDirectory, Guid gameId, Guid? saveId = null)
        {
            GameSave save;

            // Resolve the save first, so the device's save state records exactly which one was restored
            if (!saveId.HasValue)
                save = await GetLatestAsync(gameId);
            else
                save = (await GetAsync(gameId))?.FirstOrDefault(s => s.Id == saveId.Value);

            if (save == null)
            {
                logger?.LogWarning("Save {SaveId} for game {GameId} was not found on the server", saveId, gameId);
                return;
            }

            await DownloadSaveAsync(installDirectory, gameId, save);
        }

        /// <summary>
        /// Downloads and restores a specific save, then records it as this device's save state
        /// </summary>
        /// <returns>Whether the save was restored</returns>
        public async Task<bool> DownloadSaveAsync(string installDirectory, Guid gameId, GameSave save)
        {
            var manifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(installDirectory, gameId);

            if (manifest == null)
                return false;

            var destination = await DownloadAsync(save.Id, (changed) =>
            {
                OnDownloadProgress?.Invoke(changed);
            }, () =>
            {
                OnDownloadComplete?.Invoke();
            });

            if (!destination.Exists)
            {
                logger?.LogWarning("Save archive was not downloaded for game {GameId}", gameId);
                return false;
            }

            logger?.LogDebug("Save archive downloaded to {SaveTempLocation} for game {GameId}", destination, gameId);

            try
            {
                if (!await RestoreAsync(destination.FullName, installDirectory, gameId))
                    return false;

                await WriteSaveStateAsync(installDirectory, gameId, save);

                return true;
            }
            finally
            {
                if (File.Exists(destination.FullName))
                    File.Delete(destination.FullName);
            }
        }

        /// <summary>
        /// Extracts a save archive and moves its entries to their locations on disk
        /// </summary>
        /// <param name="archivePath">Path to the save archive (ZIP)</param>
        /// <param name="installDirectory">Install directory of the game the save belongs to</param>
        /// <param name="gameId">ID of the game, used for logging</param>
        /// <returns>Whether the save was restored</returns>
        internal async Task<bool> RestoreAsync(string archivePath, string installDirectory, Guid gameId)
        {
            string tempLocation = string.Empty;

            // Go into the archive and extract the files to the correct locations
            try
            {
                tempLocation = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

                Directory.CreateDirectory(tempLocation);

                bool success = RetryHelper.RetryOnException(10, TimeSpan.FromMilliseconds(200), false, () =>
                {
                    logger?.LogTrace("Extracting save archive to temporary location {TempPath}", tempLocation);

                    ExtractFilesFromZip(archivePath, tempLocation);

                    return true;
                });

                if (!success)
                    throw new ExtractionException("Could not extract the save archive. Is the file locked?");

                var manifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(tempLocation);

                // The save may come from another host, so where the game keeps its user folders here is
                // decided by the installed manifest
                var installedManifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(installDirectory, gameId);
                var userFolders = WinePrefixHelper.GetUserFolders(installedManifest ?? manifest, installDirectory);

                #region Move files
                var tempLocationFilePath = "Files";

                // Legacy support
                if (!Directory.Exists(Path.Combine(tempLocation, tempLocationFilePath)))
                    tempLocationFilePath = "Saves";

                foreach (var savePath in manifest.SavePaths.Where(sp => sp.Type == Enums.SavePathType.File && EnvironmentHelper.SupportsCurrentRuntime(sp.Platforms)))
                {
                    // Regex matches are resolved from what was packed, as the files may not exist locally yet
                    var entries = savePath.IsRegex
                        ? GetArchivedSavePathEntries(savePath, Path.Combine(tempLocation, tempLocationFilePath, savePath.Id.ToString()), installDirectory, userFolders)
                        : GetFileSavePathEntries(savePath, installDirectory, userFolders) ?? [];

                    logger?.LogTrace("Processing save path {SavePathId} with {EntryCount} entries", savePath.Id, entries.Count());

                    foreach (var entry in entries)
                    {
                        var entryPath = Path.Combine(tempLocation, tempLocationFilePath, savePath.Id.ToString(), entry.ArchivePath.Replace('/', Path.DirectorySeparatorChar));
                        var destinationPath = entry.ActualPath.ExpandEnvironmentVariables(installDirectory, folders: userFolders);

                        if (File.Exists(entryPath))
                        {
                            var destinationDirectory = Path.GetDirectoryName(destinationPath);

                            Directory.CreateDirectory(destinationDirectory);

                            // Handle individual files that were saved as an entry in the path
                            if (File.Exists(destinationPath))
                                File.Delete(destinationPath);

                            File.Move(entryPath, destinationPath);

                            logger?.LogTrace("Restored save file {ArchivePath} to {DestinationPath}", entry.ArchivePath, destinationPath);
                        }
                        else if (Directory.Exists(entryPath))
                        {
                            // Handle directories that were saved as an entry in the path
                            var entryFiles = Directory.GetFiles(entryPath, "*", SearchOption.AllDirectories);

                            foreach (var entryFile in entryFiles)
                            {
                                var fileDestination = entryFile.Replace(entryPath, destinationPath);

                                var destinationDirectory = Path.GetDirectoryName(fileDestination);

                                Directory.CreateDirectory(destinationDirectory);

                                if (File.Exists(fileDestination))
                                    File.Delete(fileDestination);

                                File.Move(entryFile, fileDestination);
                            }

                            logger?.LogTrace("Restored save directory {ArchivePath} ({FileCount} files) to {DestinationPath}", entry.ArchivePath, entryFiles.Length, destinationPath);
                        }
                        else
                        {
                            logger?.LogWarning("Save entry {ArchivePath} not found in archive at {EntryPath}", entry.ArchivePath, entryPath);
                        }
                    }
                }
                #endregion

                #region Handle registry importing
                var registryImportFilePaths = Directory.GetFiles(tempLocation, "_registry*.reg");
                var importer = new RegistryImportUtility();

                foreach (var registryImportFilePath in registryImportFilePaths)
                {
                    var registryImportFileContents = File.ReadAllText(registryImportFilePath);

                    var script = powerShellScriptFactory.Create(Enums.ScriptType.SaveDownload);

                    string adminArgument = string.Empty;
                    if (registryImportFileContents.Contains("HKEY_LOCAL_MACHINE"))
                    {
                        script.AsAdmin();
                        adminArgument = " -Verb RunAs";
                    }

                    script.UseInline($"Start-Process regedit.exe {adminArgument} -ArgumentList \"/s\", \"{registryImportFilePath}\"");

                    if (settingsProvider.CurrentValue.Debug.EnableScriptDebugging)
                    {
                        script.EnableDebug();
                    }

                    await script.ExecuteAsync<int>();
                }
                #endregion

                // Clean up temp files
                Directory.Delete(tempLocation, true);

                return true;
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Failed to extract save files for game {GameId}", gameId);

                return false;
            }
            finally
            {
                if (Directory.Exists(tempLocation))
                    Directory.Delete(tempLocation, true);
            }
        }

        public async Task<Stream> PackAsync(string installDirectory, SDK.Models.Manifest.Game manifest)
        {
            using (var savePacker = new SavePacker(installDirectory, WinePrefixHelper.GetUserFolders(manifest, installDirectory)))
            {
                if (manifest?.SavePaths.Any() ?? false)
                    savePacker.AddPaths(manifest.SavePaths.Where(sp => EnvironmentHelper.SupportsCurrentRuntime(sp.Platforms)));

                await savePacker.AddManifestAsync(manifest);

                // The packer owns its stream and disposes it, so hand back a copy
                var packed = await savePacker.PackAsync();
                var stream = new MemoryStream();

                await packed.CopyToAsync(stream);

                stream.Position = 0;

                return stream;
            }
        }

        public async Task<GameSave> UploadAsync(Stream stream, SDK.Models.Manifest.Game manifest)
        {
            return await apiRequestFactory
                .Create()
                .UseAuthenticationToken()
                .UseVersioning()
                .UseRoute($"/api/Saves/Game/{manifest.Id}/Upload?platform={EnvironmentHelper.GetCurrentRuntime()}")
                .UploadAsync<GameSave>($"game-{manifest.Id}-save", stream);
        }

        /// <returns>The uploaded save, or null if there were no save files to upload</returns>
        public async Task<GameSave> UploadAsync(string installDirectory, Guid gameId)
        {
            var manifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(installDirectory, gameId);

            using (var savePacker = new SavePacker(installDirectory, WinePrefixHelper.GetUserFolders(manifest, installDirectory)))
            {

                if (manifest?.SavePaths?.Any() ?? false)
                    savePacker.AddPaths(manifest.SavePaths.Where(sp => EnvironmentHelper.SupportsCurrentRuntime(sp.Platforms)));

                foreach (var savePath in savePacker.InstallDirectorySavePaths)
                    logger?.LogWarning(
                        "Save path {SavePathId} ({SavePath}) for {GameTitle} ({GameId}) matches the entire install directory, so the whole game is being packed as a save. Check the game's save paths on the server.",
                        savePath.Id, savePath.Path, manifest.Title, gameId);

                foreach (var savePath in savePacker.InvalidPatternSavePaths)
                    logger?.LogError(
                        "Save path {SavePathId} ({SavePath}) for {GameTitle} ({GameId}) is marked as regex but isn't a valid regular expression, so it's skipped. Check the game's save paths on the server.",
                        savePath.Id, savePath.Path, manifest.Title, gameId);

                if (savePacker.HasEntries())
                {
                    logger?.LogDebug("Packing {EntryCount} save entries for game {GameId}", savePacker.EntryCount, gameId);

                    await savePacker.AddManifestAsync(manifest);

                    // Packing releases the save files, so they aren't held open during the upload
                    var stream = await savePacker.PackAsync();

                    logger?.LogInformation("Uploading save for game {GameId}: {EntryCount} entries, {Size} bytes",
                        gameId, savePacker.EntryCount, stream.Length);

                    var save = await UploadAsync(stream, manifest);

                    logger?.LogDebug("Save uploaded for game {GameId} ({Size} bytes)", gameId, stream.Length);

                    if (save != null)
                        await WriteSaveStateAsync(installDirectory, gameId, save);

                    return save;
                }
                else
                {
                    logger?.LogDebug("No save files found to upload for game {GameId}", gameId);

                    return null;
                }
            }
        }

        public const string SaveBackupsDirectoryName = "SaveBackups";

        private const int MaxSaveBackups = 5;

        /// <summary>
        /// Packs the save on this device into the game's metadata directory, for when it is about to be
        /// replaced without anyone having been asked. The most recent backups are kept.
        /// </summary>
        /// <returns>The path of the backup</returns>
        public async Task<string> BackUpLocalSaveAsync(string installDirectory, SDK.Models.Manifest.Game manifest)
        {
            var directory = GameClient.GetMetadataFilePath(installDirectory, manifest.Id, SaveBackupsDirectoryName);
            var path = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.zip");

            Directory.CreateDirectory(directory);

            using (var stream = await PackAsync(installDirectory, manifest))
            using (var file = File.Create(path))
                await stream.CopyToAsync(file);

            // The names sort by date
            foreach (var oldBackup in Directory.GetFiles(directory, "*.zip").OrderByDescending(f => f, StringComparer.Ordinal).Skip(MaxSaveBackups))
                File.Delete(oldBackup);

            logger?.LogInformation("Backed up the save on this device for game {GameId} to {Path}", manifest.Id, path);

            return path;
        }

        public const string SaveStateFilename = "SaveState";

        /// <summary>
        /// Gets the save this device last uploaded or downloaded for the game
        /// </summary>
        /// <returns>The save state, or null if it is unknown</returns>
        public SaveState GetSaveState(string installDirectory, Guid gameId)
        {
            var path = GameClient.GetMetadataFilePath(installDirectory, gameId, SaveStateFilename);

            try
            {
                if (File.Exists(path))
                    return JsonSerializer.Deserialize<SaveState>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not read save state for game {GameId} at {Path}", gameId, path);
            }

            return null;
        }

        private async Task WriteSaveStateAsync(string installDirectory, Guid gameId, GameSave save)
        {
            var state = new SaveState
            {
                SaveId = save.Id,
                CreatedOn = AsUtc(save.CreatedOn),
            };

            try
            {
                Directory.CreateDirectory(GameClient.GetMetadataDirectoryPath(installDirectory, gameId));

                await File.WriteAllTextAsync(
                    GameClient.GetMetadataFilePath(installDirectory, gameId, SaveStateFilename),
                    JsonSerializer.Serialize(state));

                logger?.LogDebug("Save state for game {GameId} set to save {SaveId} ({CreatedOn:o})", gameId, state.SaveId, state.CreatedOn);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Could not write save state for game {GameId}", gameId);
            }
        }

        /// <summary>
        /// Gets the last write time of the newest local file in the game's file save paths
        /// </summary>
        /// <returns>The time in UTC, or null if there are no local save files</returns>
        public DateTime? GetNewestLocalSaveFileTime(string installDirectory, SDK.Models.Manifest.Game manifest)
        {
            DateTime? newest = null;

            var userFolders = WinePrefixHelper.GetUserFolders(manifest, installDirectory);

            var savePaths = manifest?.SavePaths?
                .Where(sp => sp.Type == Enums.SavePathType.File && EnvironmentHelper.SupportsCurrentRuntime(sp.Platforms)) ?? [];

            foreach (var savePath in savePaths)
            {
                foreach (var entry in GetFileSavePathEntries(savePath, installDirectory, userFolders) ?? [])
                {
                    var localPath = GetLocalPath(entry.ActualPath, installDirectory, userFolders);

                    IEnumerable<string> files;

                    if (File.Exists(localPath))
                        files = [localPath];
                    else if (Directory.Exists(localPath))
                        files = Directory.EnumerateFiles(localPath, "*", SearchOption.AllDirectories);
                    else
                        continue;

                    foreach (var file in files)
                    {
                        var writeTime = File.GetLastWriteTimeUtc(file);

                        if (newest == null || writeTime > newest)
                            newest = writeTime;
                    }
                }
            }

            return newest;
        }

        /// <summary>
        /// Save dates from the server are UTC, but are deserialized without a kind
        /// </summary>
        public static DateTime AsUtc(DateTime dateTime)
        {
            return dateTime.Kind switch
            {
                DateTimeKind.Utc => dateTime,
                DateTimeKind.Local => dateTime.ToUniversalTime(),
                _ => DateTime.SpecifyKind(dateTime, DateTimeKind.Utc),
            };
        }

        public async Task DeleteAsync(Guid id)
        {
            await apiRequestFactory
                .Create()
                .UseAuthenticationToken()
                .UseVersioning()
                .UseRoute($"/api/Saves/{id}")
                .DeleteAsync<bool>();
        }

        /// <summary>
        /// Gets the entries for a file save path as they exist on the local disk. Regex save paths only
        /// return files that currently exist, so use the archive's contents when restoring them.
        /// </summary>
        /// <param name="userFolders">Where user folder variables point, when the game runs in a Wine prefix (see <see cref="WinePrefixHelper"/>)</param>
        public IEnumerable<SavePathEntry> GetFileSavePathEntries(SDK.Models.Manifest.SavePath savePath, string installDirectory, IReadOnlyDictionary<string, string> userFolders = null)
        {
            IEnumerable<string> localPaths;

            var workingDirectory = GetLocalPath(SavePacker.GetWorkingDirectory(savePath.WorkingDirectory), installDirectory, userFolders);

            if (savePath.IsRegex)
            {
                if (!SavePacker.TryCreatePattern(savePath.Path, out var regex))
                {
                    logger?.LogError("Save path {SavePathId} ({SavePath}) is marked as regex but isn't a valid regular expression, so it's skipped", savePath.Id, savePath.Path);
                    localPaths = [];
                }
                else if (Directory.Exists(workingDirectory))
                    localPaths = Directory.GetFiles(workingDirectory, "*", SearchOption.AllDirectories)
                        .Where(p => regex.IsMatch(SavePacker.GetArchiveEntryName(p, workingDirectory, installDirectory, userFolders)))
                        .ToList();
                else
                    localPaths = [];
            }
            else
            {
                var localPath = Path.Combine(workingDirectory, GetLocalPath(savePath.Path, installDirectory, userFolders));

                localPaths = new[] { localPath };
            }

            var entries = new List<SavePathEntry>();

            foreach (var localPath in localPaths)
            {
                var actualPath = localPath.DeflateEnvironmentVariables(installDirectory, userFolders);

                entries.Add(new SavePathEntry
                {
                    ArchivePath = SavePacker.GetArchiveEntryName(localPath, workingDirectory, installDirectory, userFolders),
                    ActualPath = actualPath.Replace(Path.DirectorySeparatorChar, '/')
                });
            }

            savePath.Entries = entries;

            return entries;
        }

        private IEnumerable<SavePathEntry> GetArchivedSavePathEntries(SDK.Models.Manifest.SavePath savePath, string archiveDirectory, string installDirectory, IReadOnlyDictionary<string, string> userFolders)
        {
            if (!Directory.Exists(archiveDirectory))
                return [];

            var workingDirectory = GetLocalPath(SavePacker.GetWorkingDirectory(savePath.WorkingDirectory), installDirectory, userFolders);

            return Directory.GetFiles(archiveDirectory, "*", SearchOption.AllDirectories)
                .Select(file =>
                {
                    var archivePath = Path.GetRelativePath(archiveDirectory, file).Replace('\\', '/');
                    var localPath = Path.Combine(workingDirectory, GetLocalPath(archivePath, installDirectory, userFolders));

                    return new SavePathEntry
                    {
                        ArchivePath = archivePath,
                        ActualPath = localPath.DeflateEnvironmentVariables(installDirectory, userFolders).Replace(Path.DirectorySeparatorChar, '/'),
                    };
                })
                .ToList();
        }

        public string GetLocalPath(string path, string installDirectory, IReadOnlyDictionary<string, string> userFolders = null)
        {
            var localPath = path.ExpandEnvironmentVariables(installDirectory, folders: userFolders);

            if (Path.DirectorySeparatorChar == '/')
                localPath = localPath.Replace('\\', Path.DirectorySeparatorChar);
            else
                localPath = localPath.Replace('/', Path.DirectorySeparatorChar);

            return localPath;
        }

        public string GetActualPath(string path, string installDirectory)
        {
            var actualPath = path.DeflateEnvironmentVariables(installDirectory);

            if (Path.DirectorySeparatorChar == '\\')
                actualPath = path.Replace('/', Path.DirectorySeparatorChar);

            return actualPath;
        }

        public string GetArchivePath(string path, string workingDirectory, string installDirectory)
        {
            path = GetLocalPath(path, installDirectory);
            workingDirectory = GetLocalPath(workingDirectory, installDirectory);

            var archivePath = path.Replace(workingDirectory, "").Trim(Path.DirectorySeparatorChar);

            if (Path.DirectorySeparatorChar == '\\')
                archivePath = archivePath.Replace(Path.DirectorySeparatorChar, '/');

            return archivePath;
        }

        private void ExtractFilesFromZip(string zipPath, string destination)
        {
            using (var fs = File.OpenRead(zipPath))
            using (var ts = new TrackableStream(fs, fs.Length))
            using (var reader = ReaderFactory.OpenReader(ts, new ReaderOptions()))
            {
                reader.WriteAllToDirectory(destination, new ExtractionOptions()
                {
                    ExtractFullPath = true,
                    Overwrite = true
                });
            }
        }
    }
}
