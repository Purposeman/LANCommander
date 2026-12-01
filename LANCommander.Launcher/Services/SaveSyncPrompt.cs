using System;
using System.Threading;
using System.Threading.Tasks;
using LANCommander.Launcher.Views;
using LANCommander.SDK.Abstractions;

namespace LANCommander.Launcher.Services;

/// <summary>
/// Asks the player in the main window whether to use the server's save or the one on this computer
/// when a game starts and they differ, e.g. after playing on another computer.
/// </summary>
public class SaveSyncPrompt : ISaveSyncPrompt
{
    public Task<bool> ShouldDownloadAsync(SaveSyncRequest request, CancellationToken cancellationToken = default)
    {
        var serverSave = request.LatestSaveCreatedOn.ToLocalTime().ToString("g");

        var localSave = request.LocalSaveCreatedOn is DateTime localCreatedOn
            ? $"the save from {localCreatedOn.ToLocalTime():g}"
            : "a save that hasn't been synced";

        var message = $"The server has a save of {request.GameTitle} from {serverSave}, but this computer has {localSave}.\n\n"
            + "Use the save from the server? It replaces the save on this computer.\n\n"
            + "If you keep the save on this computer instead, it's uploaded when you quit the game, "
            + "and the server's save stays under Manage → Saves.";

        // Closing the dialog keeps the save on this computer
        return AlertOverlay.ConfirmAsync("Different Save on Server", message, "Use Server Save", "Keep This Computer's Save");
    }
}
