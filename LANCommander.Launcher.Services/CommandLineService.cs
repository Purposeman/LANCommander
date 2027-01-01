using System.Runtime.InteropServices;
using System.Text.Json;
using CommandLine;
using LANCommander.Launcher.Models;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Helpers;
using Microsoft.Extensions.Logging;
using LANCommander.SDK;
using LANCommander.SDK.Services;

namespace LANCommander.Launcher.Services
{
    public class CommandLineService(
        ILogger<CommandLineService> logger,
        AuthenticationService authenticationService,
        UserService userService,
        GameService gameService,
        GameListingService gameListingService,
        InstallService installService,
        LibraryService libraryService,
        ImportService importService,
        ProfileService profileService,
        AuthenticationClient authenticationClient,
        ScriptClient scriptClient,
        GameClient gameClient,
        SaveClient saveClient,
        RedistributableClient redistributableClient,
        ServerClient serverClient,
        IConnectionClient connectionClient,
        AddonUpdateService addonUpdateService,
        SettingsProvider<Settings.Settings> settingsProvider) : BaseService(logger)
    {
        public async Task ParseCommandLineAsync(string[] args)
        {
            await authenticationClient.ValidateTokenAsync();

                
            var result = Parser.Default.ParseArguments
                <
                    RunScriptCommandLineOptions,
                    InstallCommandLineOptions,
                    AddonsCommandLineOptions,
                    UninstallCommandLineOptions,
                    RunCommandLineOptions,
                    SyncCommandLineOptions,
                    ListCommandLineOptions,
                    DetailsCommandLineOptions,
                    SavesCommandLineOptions,
                    RestoreSaveCommandLineOptions,
                    ImportCommandLineOptions,
                    ExportCommandLineOptions,
                    UploadCommandLineOptions,
                    LoginCommandLineOptions,
                    LogoutCommandLineOptions,
                    ChangeAliasCommandLineOptions
                >(args);

            await result.WithParsedAsync<RunScriptCommandLineOptions>(RunScript);
            await result.WithParsedAsync<InstallCommandLineOptions>(Install);
            await result.WithParsedAsync<AddonsCommandLineOptions>(Addons);
            await result.WithParsedAsync<UninstallCommandLineOptions>(Uninstall);
            await result.WithParsedAsync<RunCommandLineOptions>(Run);
            await result.WithParsedAsync<SyncCommandLineOptions>(Sync);
            await result.WithParsedAsync<ListCommandLineOptions>(List);
            await result.WithParsedAsync<DetailsCommandLineOptions>(Details);
            await result.WithParsedAsync<SavesCommandLineOptions>(Saves);
            await result.WithParsedAsync<RestoreSaveCommandLineOptions>(RestoreSave);
            await result.WithParsedAsync<ImportCommandLineOptions>(Import);
            await result.WithParsedAsync<ExportCommandLineOptions>(Export);
            await result.WithParsedAsync<UploadCommandLineOptions>(Upload);
            await result.WithParsedAsync<LoginCommandLineOptions>(Login);
            await result.WithParsedAsync<LogoutCommandLineOptions>(Logout);
            await result.WithParsedAsync<ChangeAliasCommandLineOptions>(ChangeAlias);
        }

        private async Task RunScript(RunScriptCommandLineOptions options)
        {
            if (options.RedistributableId is { } redistributableId)
            {
                await RunRedistributableScript(options, redistributableId);
                return;
            }

            if (options.ToolId is { } toolId)
            {
                await RunToolScript(options, toolId);
                return;
            }

            switch (options.Type)
            {
                case SDK.Enums.ScriptType.Install:
                    await scriptClient.Game_RunInstallScriptAsync(options.InstallDirectory, options.GameId);
                    break;

                case SDK.Enums.ScriptType.Uninstall:
                    await scriptClient.Game_RunUninstallScriptAsync(options.InstallDirectory, options.GameId);
                    break;

                case SDK.Enums.ScriptType.BeforeStart:
                    await scriptClient.Game_RunBeforeStartScriptAsync(options.InstallDirectory, options.GameId);
                    break;

                case SDK.Enums.ScriptType.AfterStop:
                    await scriptClient.Game_RunAfterStopScriptAsync(options.InstallDirectory, options.GameId);
                    break;

                case SDK.Enums.ScriptType.NameChange:
                    await scriptClient.Game_RunNameChangeScriptAsync(options.InstallDirectory, options.GameId, options.NewPlayerAlias ?? Settings.Settings.DEFAULT_GAME_USERNAME);
                    break;

                case SDK.Enums.ScriptType.KeyChange:
                    await scriptClient.Game_RunKeyChangeScriptAsync(options.InstallDirectory, options.GameId, options.AllocatedKey);
                    break;
            }
        }

        private async Task RunRedistributableScript(RunScriptCommandLineOptions options, Guid redistributableId)
        {
            switch (options.Type)
            {
                case SDK.Enums.ScriptType.Install:
                    await scriptClient.Redistributable_RunInstallScriptAsync(options.InstallDirectory, options.GameId, redistributableId);
                    break;

                case SDK.Enums.ScriptType.Uninstall:
                    await scriptClient.Redistributable_RunUninstallScriptAsync(options.InstallDirectory, options.GameId, redistributableId);
                    break;

                case SDK.Enums.ScriptType.BeforeStart:
                    await scriptClient.Redistributable_RunBeforeStartScriptAsync(options.InstallDirectory, options.GameId, redistributableId);
                    break;

                case SDK.Enums.ScriptType.AfterStop:
                    await scriptClient.Redistributable_RunAfterStopScriptAsync(options.InstallDirectory, options.GameId, redistributableId);
                    break;

                case SDK.Enums.ScriptType.NameChange:
                    await scriptClient.Redistributable_RunNameChangeScriptAsync(options.InstallDirectory, options.GameId, redistributableId, options.NewPlayerAlias ?? Settings.Settings.DEFAULT_GAME_USERNAME);
                    break;

                default:
                    Logger.LogWarning("{ScriptType} scripts for redistributables cannot be run from the command line", options.Type);
                    break;
            }
        }

        private async Task RunToolScript(RunScriptCommandLineOptions options, Guid toolId)
        {
            switch (options.Type)
            {
                case SDK.Enums.ScriptType.Install:
                    await scriptClient.Tool_RunInstallScriptAsync(options.InstallDirectory, toolId);
                    break;

                case SDK.Enums.ScriptType.Uninstall:
                    await scriptClient.Tool_RunUninstallScriptAsync(options.InstallDirectory, toolId);
                    break;

                case SDK.Enums.ScriptType.BeforeStart:
                    await scriptClient.Tool_RunBeforeStartScriptAsync(options.InstallDirectory, toolId);
                    break;

                case SDK.Enums.ScriptType.AfterStop:
                    await scriptClient.Tool_RunAfterStopScriptAsync(options.InstallDirectory, toolId);
                    break;

                default:
                    Logger.LogWarning("{ScriptType} scripts for tools cannot be run from the command line", options.Type);
                    break;
            }
        }

        private async Task Install(InstallCommandLineOptions options)
        {
            Logger.LogInformation("Downloading and installing game with ID {GameId}...", options.GameId);

            try
            {
                var game = await gameService.GetAsync(options.GameId);

                // A game the user hasn't added yet is added first, as the launcher's Install button does
                if (game == null)
                {
                    Logger.LogInformation("Adding game {GameId} to the library", options.GameId);

                    await importService.ImportGameAsync(options.GameId);
                    await libraryService.AddToLibraryAsync(options.GameId);

                    game = await gameService.GetAsync(options.GameId)
                        ?? throw new InvalidOperationException("The game could not be added to the library");
                }

                var addons = options.Addons == null
                    ? await GetDefaultAddonsAsync(game.Id)
                    : await GetChosenAddonsAsync(game.Id, options.Addons);

                using (var reporting = new CancellationTokenSource())
                using (CancelInstallOnTermination())
                {
                    var reporter = String.IsNullOrWhiteSpace(options.Progress)
                        ? Task.CompletedTask
                        : ReportInstallProgressAsync(options.Progress, reporting.Token);

                    try
                    {
                        // Adding to the empty queue starts the install
                        await installService.Add(game, options.InstallDirectory, addons);
                        await installService.Next();
                    }
                    finally
                    {
                        reporting.Cancel();
                        await reporter;
                    }
                }

                // The queue saves the game through its own database context, so the game read here is out of date
                var item = installService.Queue.FirstOrDefault(i => i.Id == game.Id);

                if (item?.Status != InstallStatus.Complete)
                    throw new InvalidOperationException($"{game.Title} was not installed");

                Logger.LogInformation("Successfully installed {Title} to directory {InstallDirectory}", game.Title, item.InstallDirectory);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Game could not be installed");

                Environment.ExitCode = 1;
            }
        }

        /// <summary>Steam and the Decky plugin stop an install by terminating this process</summary>
        private IDisposable? CancelInstallOnTermination()
        {
            if (OperatingSystem.IsWindows())
                return null;

            return PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                var active = installService.Queue.Where(i => i.State).ToList();

                if (active.Count == 0)
                    return;

                context.Cancel = true;

                Logger.LogInformation("Asked to terminate, canceling the install");

                foreach (var item in active)
                    _ = installService.CancelInstallAsync(item.Id);
            });
        }

        /// <summary>
        /// Keeps a file with what's being installed and how far it has come, for programs that show the
        /// progress, as the log goes to the console. Replaced whole each time, so it's never read half written.
        /// It runs on a thread of its own, so it keeps going whatever the install does with the thread pool.
        /// </summary>
        private Task ReportInstallProgressAsync(string path, CancellationToken cancellationToken)
        {
            var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";

            void Write()
            {
                IInstallQueueItem[] queue;

                // The queue changes as the install goes on; the next round tries again
                try
                {
                    queue = installService.Queue.ToArray();
                }
                catch (InvalidOperationException)
                {
                    return;
                }

                var item = queue.FirstOrDefault(i => i.State && i.Status != InstallStatus.Queued)
                    ?? queue.FirstOrDefault(i => i.State)
                    ?? queue.LastOrDefault();

                if (item == null)
                    return;

                var progress = new
                {
                    item.Title,
                    Status = item.Status.ToString(),
                    item.BytesDownloaded,
                    item.TotalBytes,
                    item.TransferSpeed,
                };

                try
                {
                    File.WriteAllText(temporaryPath, JsonSerializer.Serialize(progress, JsonSerializerOptions.Web));
                    File.Move(temporaryPath, path, true);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Could not write the install's progress to {Path}", path);
                }
            }

            return Task.Factory.StartNew(() =>
            {
                while (!cancellationToken.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(500)))
                    Write();

                Write();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>The mods the launcher's install dialog selects at first: those meant for this computer's platform</summary>
        /// <summary>The mods given by --Addons, of those the game has</summary>
        private async Task<SDK.Models.Game[]?> GetChosenAddonsAsync(Guid gameId, string chosen)
        {
            var ids = chosen.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(id => Guid.TryParse(id, out var guid) ? guid : Guid.Empty)
                .Where(id => id != Guid.Empty)
                .ToHashSet();

            if (ids.Count == 0)
                return null;

            var addons = (await gameClient.GetAddonsAsync(gameId))?.Where(a => ids.Contains(a.Id)).ToArray() ?? [];

            if (addons.Length < ids.Count)
                Logger.LogWarning("{Missing} of the mods given aren't mods of game {GameId}", ids.Count - addons.Length, gameId);

            return addons.Length > 0 ? addons : null;
        }

        /// <summary>
        /// Writes the mods offered when installing the game, as the launcher's install dialog offers them: those
        /// only for another platform are left out, and those for this one are selected.
        /// </summary>
        private async Task Addons(AddonsCommandLineOptions options)
        {
            try
            {
                var addons = (await gameClient.GetAddonsAsync(options.GameId))?.ToArray() ?? [];
                var matches = await AddonPlatformFilter.GetMatchesAsync(gameClient, addons, Logger);

                var offered = addons
                    .Where(a => matches.GetValueOrDefault(a.Id) != AddonPlatformMatch.OtherPlatform)
                    .OrderBy(a => a.Type)
                    .ThenBy(a => a.Title ?? string.Empty)
                    .Select(a => new
                    {
                        a.Id,
                        Title = a.Title ?? "Unknown",
                        Type = a.Type.ToString(),
                        Selected = matches.GetValueOrDefault(a.Id) == AddonPlatformMatch.ThisPlatform,
                    })
                    .ToList();

                var temporaryPath = $"{options.Output}.{Guid.NewGuid():N}.tmp";

                await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(offered, JsonSerializerOptions.Web));

                File.Move(temporaryPath, options.Output, true);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Could not list the mods of game {GameId}", options.GameId);

                Environment.ExitCode = 1;
            }
        }

        private async Task<SDK.Models.Game[]?> GetDefaultAddonsAsync(Guid gameId)
        {
            try
            {
                var addons = (await gameClient.GetAddonsAsync(gameId))?.ToArray() ?? [];
                var matches = await AddonPlatformFilter.GetMatchesAsync(gameClient, addons, Logger);
                var selected = addons.Where(a => matches.GetValueOrDefault(a.Id) == AddonPlatformMatch.ThisPlatform).ToArray();

                return selected.Length > 0 ? selected : null;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Could not get the mods of game {GameId}", gameId);
                return null;
            }
        }

        private async Task Uninstall(UninstallCommandLineOptions options)
        {
            Logger.LogInformation($"Uninstalling game with ID {options.GameId}...");

            try
            {
                var game = await gameService.GetAsync(options.GameId);

                if (game is not { Installed: true })
                    throw new InvalidOperationException($"{game?.Title ?? "The game"} isn't installed");

                var installDirectory = game.InstallDirectory;

                await gameService.UninstallAsync(game);

                Logger.LogInformation("Game successfully uninstalled from {InstallDirectory}", installDirectory);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Game could not be uninstalled");

                Environment.ExitCode = 1;
            }
        }

        private async Task Run(RunCommandLineOptions options)
        {
            Logger.LogInformation("Running game with ID {GameId}...", options.GameId);

            try
            {
                var game = await gameService.GetAsync(options.GameId);

                if (game is not { Installed: true })
                    throw new InvalidOperationException($"{game?.Title ?? "The game"} isn't installed");

                // Steam starts games this way, so their updates and their mods' are installed here first
                game = await UpdateBeforeRunAsync(game);

                var actions = (await gameClient.GetActionsAsync(game.InstallDirectory, game.Id))?.ToList() ?? [];

                // An action that was asked for but doesn't exist isn't replaced with a different one
                var action = options.ActionId != Guid.Empty
                    ? actions.FirstOrDefault(a => a.Id == options.ActionId)
                    : ActionTypes.SelectDefault(actions);

                if (action == null)
                    throw new InvalidOperationException($"{game.Title} has no such action that can run on this computer");

                using var termination = StopGameOnTermination(game.Id);

                await gameService.Run(game, action);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Game could not run");

                Environment.ExitCode = 1;
            }
        }

        /// <summary>
        /// Installs the game's update and its mods' before it starts, when the game takes updates. Without a
        /// connection to the server, or when an update fails, the game starts as it is.
        /// </summary>
        private async Task<Data.Models.Game> UpdateBeforeRunAsync(Data.Models.Game game)
        {
            if (!game.AutoUpdate || connectionClient.IsOfflineMode())
                return game;

            try
            {
                using (CancelInstallOnTermination())
                {
                    if (await gameClient.CheckForUpdateAsync(game.Id, game.InstalledVersion, game.InstalledVersionId))
                    {
                        Logger.LogInformation("Updating {GameTitle} before it starts", game.Title);

                        // The queue goes by the library's latest version, as after the launcher's own check
                        await importService.ImportGameAsync(game.Id);
                        game = await gameService.ReloadAsync(game) ?? game;

                        await installService.Add(game, game.InstallDirectory);
                        await installService.Next();

                        game = await ReportQueuedAsync(game, "updated");
                    }

                    var addonUpdates = await addonUpdateService.CheckAsync(game);

                    if (addonUpdates.Any)
                    {
                        Logger.LogInformation("Updating the mods of {GameTitle} before it starts", game.Title);

                        await addonUpdateService.QueueAsync(game, addonUpdates, waitForInstall: true);
                        await installService.Next();

                        game = await ReportQueuedAsync(game, "given its mods' updates");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Could not update {GameTitle}, starting it as it is", game.Title);
            }

            return game;
        }

        /// <summary>Logs how the game's queued install went and reads the game as the queue saved it</summary>
        private async Task<Data.Models.Game> ReportQueuedAsync(Data.Models.Game game, string what)
        {
            var item = installService.Queue.LastOrDefault(i => i.Id == game.Id);

            if (item?.Status == InstallStatus.Complete)
                Logger.LogInformation("{GameTitle} was {What}", game.Title, what);
            else
                Logger.LogWarning("{GameTitle} was not {What} ({Status}), starting it as it is", game.Title, what, item?.Status);

            // The queue saves the game through its own database context
            return await gameService.ReloadAsync(game) ?? game;
        }

        /// <summary>
        /// Steam ends a game by terminating the process it started, which is this one. Stopping the game
        /// instead lets this process go on to upload the save and end the play session.
        /// </summary>
        private IDisposable? StopGameOnTermination(Guid gameId)
        {
            if (OperatingSystem.IsWindows())
                return null;

            return PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                // Before the game has started there is nothing to finish
                if (!gameClient.IsRunning(gameId))
                    return;

                context.Cancel = true;

                Logger.LogInformation("Asked to terminate, stopping game {GameId}", gameId);

                _ = gameClient.Stop(gameId);
            });
        }

        private async Task Sync(SyncCommandLineOptions options)
        {
            Logger.LogInformation("Syncing games from server...");

            /*importService.OnImportComplete += async () =>
            {
                Logger.LogInformation("Sync complete!");
            };

            importService.OnImportFailed += async (Exception ex) =>
            {
                Logger.LogError(ex, "Sync failed!");
            };*/

            await importService.ImportAsync();
        }

        private async Task List(ListCommandLineOptions options)
        {
            try
            {
                var listing = await gameListingService.GetAsync();

                // Written to a file, as the log goes to the console. Moved into place once complete, so
                // whoever reads it never sees half a list.
                var temporaryPath = $"{options.Output}.{Guid.NewGuid():N}.tmp";

                await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(listing, JsonSerializerOptions.Web));

                File.Move(temporaryPath, options.Output, true);

                Logger.LogInformation("Wrote {Count} games to {Path}", listing.Games.Count, options.Output);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Could not list games");

                Environment.ExitCode = 1;
            }
        }

        private async Task Details(DetailsCommandLineOptions options)
        {
            try
            {
                var details = await gameListingService.GetDetailsAsync(options.GameId)
                    ?? throw new InvalidOperationException($"There is no game with ID {options.GameId}");

                // Moved into place once complete, as with List
                var temporaryPath = $"{options.Output}.{Guid.NewGuid():N}.tmp";

                await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(details, JsonSerializerOptions.Web));

                File.Move(temporaryPath, options.Output, true);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Could not get the details of game {GameId}", options.GameId);

                Environment.ExitCode = 1;
            }
        }

        private async Task Saves(SavesCommandLineOptions options)
        {
            try
            {
                var saves = (await saveClient.GetAsync(options.GameId) ?? [])
                    .OrderByDescending(s => s.CreatedOn)
                    .Select(s => new GameListingSave { Id = s.Id, CreatedOn = SaveClient.AsUtc(s.CreatedOn), Size = s.Size })
                    .ToList();

                var temporaryPath = $"{options.Output}.{Guid.NewGuid():N}.tmp";

                await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(saves, JsonSerializerOptions.Web));

                File.Move(temporaryPath, options.Output, true);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Could not list the saves of game {GameId}", options.GameId);

                Environment.ExitCode = 1;
            }
        }

        private async Task RestoreSave(RestoreSaveCommandLineOptions options)
        {
            try
            {
                var game = await gameService.GetAsync(options.GameId);

                if (game is not { Installed: true } || String.IsNullOrWhiteSpace(game.InstallDirectory))
                    throw new InvalidOperationException($"{game?.Title ?? "The game"} isn't installed");

                var save = (await saveClient.GetAsync(options.GameId))?.FirstOrDefault(s => s.Id == options.SaveId)
                    ?? throw new InvalidOperationException($"There is no save with ID {options.SaveId}");

                var manifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(game.InstallDirectory, game.Id)
                    ?? throw new InvalidOperationException($"{game.Title} has no manifest");

                // The save there is kept, as the one chosen replaces it
                if (saveClient.GetNewestLocalSaveFileTime(game.InstallDirectory, manifest) != null)
                    await saveClient.BackUpLocalSaveAsync(game.InstallDirectory, manifest);

                if (!await saveClient.DownloadSaveAsync(game.InstallDirectory, game.Id, save))
                    throw new InvalidOperationException("The save could not be restored");

                Logger.LogInformation("Restored save {SaveId} of {Title}", save.Id, game.Title);
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Could not restore save {SaveId} of game {GameId}", options.SaveId, options.GameId);

                Environment.ExitCode = 1;
            }
        }

        private async Task Import(ImportCommandLineOptions options)
        {
            if (!File.Exists(options.Path))
            {
                Logger.LogInformation("File not found! Check your path!");
                return;
            }

            switch (options.Type)
            {
                case ArchiveType.Game:
                    Logger.LogInformation("Uploading game import file to server...");

                    await gameClient.ImportAsync(options.Path);
                    break;

                case ArchiveType.Redistributable:
                    Logger.LogInformation("Uploading redistributable archive file to server...");

                    await redistributableClient.ImportAsync(options.Path);
                    break;

                case ArchiveType.Server:
                    Logger.LogInformation("Uploading server archive file to server...");

                    await serverClient.ImportAsync(options.Path);
                    break;
            }

            Logger.LogInformation("Import complete!");
        }

        private async Task Export(ExportCommandLineOptions options)
        {
            if (File.Exists(options.Path))
            {
                Logger.LogInformation("A file at the specific path already exists!");
                return;
            }

            switch (options.Type)
            {
                case ArchiveType.Game:
                    Logger.LogInformation("Exporting game from server...");

                    await gameClient.ExportAsync(options.Path, options.Id);
                    break;

                case ArchiveType.Redistributable:
                    Logger.LogInformation("Exporting redistributable from server...");

                    await redistributableClient.ExportAsync(options.Path, options.Id);
                    break;

                case ArchiveType.Server:
                    Logger.LogInformation("Exporting server from server...");

                    await serverClient.ExportAsync(options.Path, options.Id);
                    break;
            }

            Logger.LogInformation($"Successfully exported game to {options.Path}");
        }

        private async Task Upload(UploadCommandLineOptions options)
        {
            if (!File.Exists(options.Path))
            {
                Logger.LogInformation("File not found! Check your path!");
                return;
            }

            switch (options.Type)
            {
                case ArchiveType.Game:
                    Logger.LogInformation("Uploading game archive to server...");

                    await gameClient.UploadArchiveAsync(options.Path, options.Id, options.Version, options.Changelog);
                    break;

                case ArchiveType.Redistributable:
                    Logger.LogInformation("Uploading redistributable archive to server...");

                    await redistributableClient.UploadArchiveAsync(options.Path, options.Id, options.Version, options.Changelog);
                    break;
            }
        }

        private async Task Login(LoginCommandLineOptions options)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(options.ServerAddress))
                    options.ServerAddress = settingsProvider.CurrentValue.Authentication.ServerAddress.ToString();

                if (String.IsNullOrWhiteSpace(options.ServerAddress))
                    throw new ArgumentException("A server address must be specified");

                await connectionClient.UpdateServerAddressAsync(options.ServerAddress);

                var token = await authenticationClient.AuthenticateAsync(options.Username, options.Password, connectionClient.GetServerAddress());
                
                settingsProvider.Update(s =>
                {
                    s.Authentication.Token = token;
                    s.Authentication.ServerAddress = connectionClient.GetServerAddress();
                });

                Logger.LogInformation("Logged in!");
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to log in!");
            }
        }

        private async Task Logout(LogoutCommandLineOptions options)
        {
            await authenticationClient.LogoutAsync();
            
            settingsProvider.Update(s =>
            {
                s.Authentication.Token = null;
                s.Authentication.OfflineModeEnabled = false;
            });
        }

        private async Task ChangeAlias(ChangeAliasCommandLineOptions options)
        {
            var currentUser = await userService.GetAsync(authenticationService.GetUserId());
            
            await profileService.ChangeAlias(options.Alias);

            Logger.LogInformation($"Changed current user's alias from {currentUser.Alias} to {options.Alias}");
        }
    }
}
