using LANCommander.SDK.Models.Manifest;
using LANCommander.SDK.Services;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services.Import.Importers;

public class MediaImporter(
    ILogger<MediaImporter> logger,
    MediaService mediaService,
    GameService gameService,
    GameImporter gameImporter,
    MediaClient mediaClient) : BaseImporter<Media>
{
    public override string GetKey(Media record)
        => $"{nameof(Media)}/{record.Id}";

    public override async Task<ImportItemInfo<Media>> GetImportInfoAsync(Media record, BaseManifest manifest) =>
        new()
        {
            Type = nameof(Media),
            Name = string.IsNullOrWhiteSpace(record.Name) ? record.Type.ToString() : $"{record.Type} - {record.Name}",
            Record = record,
            Manifest = manifest,
        };

    public override async Task<bool> CanImportAsync(Media record)
    {
        var existing = await mediaService.GetAsync(record.Id);
        
        if (existing == null)
            return true;

        if (record.UpdatedOn > existing.ImportedOn)
            return true;

        return !mediaService.FileExists(existing);
    }

    public override async Task<bool> AddAsync(ImportItemInfo<Media> importItemInfo)
    {
        try
        {
            if (importItemInfo.Manifest is not Game game)
                return false;

            if (ImportContext is null)
            {
                throw new InvalidOperationException("The ImportContext has not been set. Ensure that the UseContext method is called before importing.");
            }

            if (ImportContext.InQueue(game, gameImporter))
                return false;

            var media = new Data.Models.Media
            {
                Id = importItemInfo.Record.Id,
                FileId = importItemInfo.Record.FileId,
                Game = await gameService.GetAsync(game.Id),
                CreatedOn = importItemInfo.Record.CreatedOn,
                Type = importItemInfo.Record.Type,
                UpdatedOn = importItemInfo.Record.UpdatedOn,
                SourceUrl = importItemInfo.Record.SourceUrl,
                MimeType = importItemInfo.Record.MimeType,
                Crc32 = importItemInfo.Record.Crc32 ?? string.Empty,
                SortOrder = await GetSortOrderAsync(importItemInfo.Record.Id, 0),
                ImportedOn = DateTime.UtcNow,
            };

            media = await mediaService.AddAsync(media);

            // Defer download to parallel batch after queue processing
            ImportContext.PendingMediaDownloads.Add(new PendingMediaDownload { Media = media });

            return true;
        }
        catch(InvalidOperationException ex)
        {
            logger.LogError(ex, "Failed to add media due to invalid operation | {Key}", GetKey(importItemInfo.Record));
            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not add media | {Key}", GetKey(importItemInfo.Record));
            return false;
        }
    }

    public override async Task<bool> UpdateAsync(ImportItemInfo<Media> importItemInfo)
    {
        var game = importItemInfo.Manifest as Game;

        if (game == null)
            return false;

        if (ImportContext.InQueue(game, gameImporter))
            return false;

        var existing = importItemInfo.ExistingEntity as Data.Models.Media
            ?? await mediaService.GetAsync(importItemInfo.Record.Id);

        // Cached files are keyed by file ID and checksum, so a replaced image lands at a new path.
        // Drop the old one rather than leaving it behind in the media directory forever.
        var fileChanged = existing.FileId != importItemInfo.Record.FileId
                          || existing.Crc32 != (importItemInfo.Record.Crc32 ?? string.Empty);

        if (fileChanged)
            mediaService.DeleteLocalMediaFile(existing);

        existing.FileId = importItemInfo.Record.FileId;
        existing.Game = await gameService.GetAsync(game.Id);
        existing.CreatedOn = importItemInfo.Record.CreatedOn;
        existing.Type = importItemInfo.Record.Type;
        existing.UpdatedOn = importItemInfo.Record.UpdatedOn;
        existing.SourceUrl = importItemInfo.Record.SourceUrl;
        existing.MimeType = importItemInfo.Record.MimeType;
        existing.Crc32 = importItemInfo.Record.Crc32 ?? string.Empty;
        existing.SortOrder = await GetSortOrderAsync(importItemInfo.Record.Id, existing.SortOrder);
        existing.ImportedOn = DateTime.UtcNow;

        await mediaService.UpdateAsync(existing);

        // Defer download to parallel batch after queue processing. A change that leaves the file
        // as it was (a new name or position) doesn't need it downloaded again.
        if (fileChanged || !mediaService.FileExists(existing))
            ImportContext.PendingMediaDownloads.Add(new PendingMediaDownload { Media = existing });

        return true;
    }

    public override async Task<bool> ExistsAsync(ImportItemInfo<Media> importItemInfo)
    {
        var existing = await mediaService.GetAsync(importItemInfo.Record.Id);
        if (existing != null)
        {
            importItemInfo.ExistingEntity = existing;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The order the media is shown in on the server. Game manifests don't carry it, so it's read
    /// from the media itself; on failure the media keeps <paramref name="fallback"/>.
    /// </summary>
    private async Task<int> GetSortOrderAsync(Guid mediaId, int fallback)
    {
        try
        {
            var media = await mediaClient.GetAsync(mediaId);

            return media?.SortOrder ?? fallback;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not read the sort order of media {MediaId}", mediaId);

            return fallback;
        }
    }
}
