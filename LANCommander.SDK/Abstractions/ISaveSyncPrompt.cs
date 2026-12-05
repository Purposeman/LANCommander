using System;
using System.Threading;
using System.Threading.Tasks;
using LANCommander.SDK.Models;

namespace LANCommander.SDK.Abstractions;

/// <summary>
/// Asks the player whether to use the server's latest save when it isn't the one this device last
/// synced, e.g. because another device played since. Optional: where none is registered, such as
/// when a game is started from the command line, the local save is backed up and the latest save is
/// downloaded. The save that is played is uploaded when the game exits, and the other remains on the server.
/// </summary>
public interface ISaveSyncPrompt
{
    /// <returns>True to download the server's latest save, false to keep the local save, or null if no one
    /// could be asked, which is handled as if there were no prompt</returns>
    Task<bool?> ShouldDownloadAsync(SaveSyncRequest request, CancellationToken cancellationToken = default);
}

/// <summary>A save on the server that differs from the one this device last synced.</summary>
/// <param name="GameId">The game being played.</param>
/// <param name="GameTitle">Its title.</param>
/// <param name="LatestSave">The server's latest save.</param>
/// <param name="LatestSaveCreatedOn">When the server's latest save was created, in UTC.</param>
/// <param name="LocalSaveCreatedOn">When the save this device last synced was created, in UTC, or null if it's unknown.</param>
/// <param name="LocalFilesModifiedOn">When the save files on this device were last changed, in UTC. Later than
/// <paramref name="LocalSaveCreatedOn"/> if the game was played since, e.g. offline.</param>
public sealed record SaveSyncRequest(
    Guid GameId,
    string GameTitle,
    GameSave LatestSave,
    DateTime LatestSaveCreatedOn,
    DateTime? LocalSaveCreatedOn,
    DateTime? LocalFilesModifiedOn);
