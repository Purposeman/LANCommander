using LANCommander.SDK.Services;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services
{
    /// <summary>How a mod's platforms on the server relate to this computer</summary>
    public enum AddonPlatformMatch
    {
        /// <summary>No Windows or Linux platform given: offered everywhere, as before</summary>
        Any,

        /// <summary>Meant for this computer's platform: selected by default</summary>
        ThisPlatform,

        /// <summary>Only meant for another platform: not offered</summary>
        OtherPlatform,
    }

    /// <summary>
    /// Offers mods by the platform of the computer they're installed on, going by the Platforms the mod has
    /// on the server: "Windows" (or "PC (Microsoft Windows)") and "Linux" (or "SteamOS"). A mod only needed
    /// when the game runs in Proton is marked Linux.
    /// </summary>
    public static class AddonPlatformFilter
    {
        public static AddonPlatformMatch Match(IEnumerable<string>? platformNames, bool windowsHost, bool linuxHost)
        {
            var names = (platformNames ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();

            var forWindows = names.Any(n => n.Contains("Windows", StringComparison.OrdinalIgnoreCase));
            var forLinux = names.Any(n => n.Contains("Linux", StringComparison.OrdinalIgnoreCase)
                || n.Contains("SteamOS", StringComparison.OrdinalIgnoreCase));

            if ((!forWindows && !forLinux) || (!windowsHost && !linuxHost))
                return AddonPlatformMatch.Any;

            var forThisHost = (windowsHost && forWindows) || (linuxHost && forLinux);

            return forThisHost ? AddonPlatformMatch.ThisPlatform : AddonPlatformMatch.OtherPlatform;
        }

        public static AddonPlatformMatch Match(IEnumerable<string>? platformNames)
            => Match(platformNames, OperatingSystem.IsWindows(), OperatingSystem.IsLinux());

        /// <summary>
        /// Looks up each mod's platforms on the server, which the list of mods doesn't carry. A mod that can't
        /// be looked up is offered as before.
        /// </summary>
        public static async Task<Dictionary<Guid, AddonPlatformMatch>> GetMatchesAsync(
            GameClient gameClient, IEnumerable<SDK.Models.Game> addons, ILogger? logger = null)
        {
            var lookups = addons.Select(async addon =>
            {
                try
                {
                    var game = await gameClient.GetAsync(addon.Id);

                    return (addon.Id, Match(game?.Platforms?.Select(p => p.Name)));
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Could not look up the platforms of mod {Title}", addon.Title);

                    return (addon.Id, AddonPlatformMatch.Any);
                }
            });

            return (await Task.WhenAll(lookups)).ToDictionary(m => m.Item1, m => m.Item2);
        }
    }
}
