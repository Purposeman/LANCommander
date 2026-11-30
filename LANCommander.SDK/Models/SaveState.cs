using System;

namespace LANCommander.SDK.Models
{
    /// <summary>
    /// The save this device last synced with the server, either by uploading or downloading it.
    /// Stored per device in the game's metadata directory, so play sessions from other devices
    /// can't make an older local save look up to date.
    /// </summary>
    public class SaveState
    {
        public Guid SaveId { get; set; }

        /// <summary>
        /// When the server created the save, in UTC
        /// </summary>
        public DateTime CreatedOn { get; set; }
    }
}
