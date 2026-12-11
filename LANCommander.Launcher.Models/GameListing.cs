namespace LANCommander.Launcher.Models
{
    /// <summary>The games the List command writes for other programs, such as the Decky plugin</summary>
    public class GameListing
    {
        /// <summary>Whether the list comes from the server. Otherwise it's the local library as last synced.</summary>
        public bool Online { get; set; }

        public List<GameListingItem> Games { get; set; } = [];

        /// <summary>The folders games can be installed to, as set in the launcher. Install uses the first unless told otherwise.</summary>
        public List<string> InstallDirectories { get; set; } = [];
    }

    public class GameListingItem
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string SortTitle { get; set; } = "";
        public bool Installed { get; set; }
        public bool UpdateAvailable { get; set; }
        public bool InLibrary { get; set; }

        /// <summary>
        /// The ways to play an installed game, e.g. classic and remastered. The player chooses when there's
        /// more than one; Run starts the first unless told otherwise.
        /// </summary>
        public List<GameListingAction> Actions { get; set; } = [];

        public GameListingMedia? Cover { get; set; }
        public GameListingMedia? Background { get; set; }
        public GameListingMedia? Logo { get; set; }
        public GameListingMedia? Grid { get; set; }
    }

    public class GameListingAction
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    public class GameListingMedia
    {
        public Guid Id { get; set; }

        /// <summary>Changes when the file does</summary>
        public string? Crc32 { get; set; }

        public string? MimeType { get; set; }

        /// <summary>The file on this computer, or null if it hasn't been downloaded</summary>
        public string? Path { get; set; }

        /// <summary>A smaller version of the image on the server</summary>
        public string? ThumbnailUrl { get; set; }
    }

    /// <summary>What the Details command writes about one game, for its page in other programs</summary>
    public class GameDetails
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string? Description { get; set; }
        /// <summary>The server's notes about the game, in Markdown, or null if it has none</summary>
        public string? Notes { get; set; }
        public DateTime? ReleasedOn { get; set; }
        public List<string> Developers { get; set; } = [];
        public List<string> Publishers { get; set; } = [];
        public List<string> Genres { get; set; } = [];
        public List<string> Platforms { get; set; } = [];
        public List<string> Collections { get; set; } = [];
        public List<GameListingMedia> Screenshots { get; set; } = [];
        public List<GameDetailsVideo> Videos { get; set; } = [];

        /// <summary>What the install downloads, or null if it isn't known, as without the server</summary>
        public long? DownloadSize { get; set; }

        /// <summary>What the install takes on disk, or null if it isn't known</summary>
        public long? InstallSize { get; set; }

        // The game's images, which the list only has for games in the local library
        public GameListingMedia? Cover { get; set; }
        public GameListingMedia? Background { get; set; }
        public GameListingMedia? Logo { get; set; }
        public GameListingMedia? Grid { get; set; }
    }

    public class GameDetailsVideo
    {
        public Guid Id { get; set; }
        public string? Name { get; set; }

        /// <summary>Where the server streams it from, which takes range requests</summary>
        public string StreamUrl { get; set; } = "";
    }

    /// <summary>A save on the server, as the Saves command lists it</summary>
    public class GameListingSave
    {
        public Guid Id { get; set; }
        public DateTime CreatedOn { get; set; }
        public long Size { get; set; }
    }
}
