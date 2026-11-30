using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Extensions;
using LANCommander.SDK.Models;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace LANCommander.SDK.Helpers
{
    /// <summary>
    /// Maps Windows user folders to the Wine prefix of a game that runs through a compatibility runtime
    /// (e.g. umu/Proton), so save paths like %USERPROFILE%/Documents point at the folders the game
    /// actually writes to instead of at variables the host doesn't have.
    /// </summary>
    public static class WinePrefixHelper
    {
        public const string PrefixOptionName = "WINEPREFIX";

        /// <summary>
        /// Used when the compatibility runtime doesn't declare a prefix option
        /// </summary>
        public const string DefaultPrefix = "{InstallDir}/.umu";

        /// <summary>
        /// The user Proton creates in every prefix
        /// </summary>
        public const string PrefixUserName = "steamuser";

        /// <summary>
        /// Gets the Windows user folders inside the game's Wine prefix, keyed by the variable name used in
        /// save paths (without the surrounding %).
        /// </summary>
        /// <returns>The folders, or an empty dictionary when the game doesn't run through a Windows compatibility runtime on this host</returns>
        public static IReadOnlyDictionary<string, string> GetUserFolders(Models.Manifest.Game manifest, string installDirectory)
        {
            var prefix = GetPrefix(manifest, installDirectory);

            if (string.IsNullOrWhiteSpace(prefix))
                return new Dictionary<string, string>();

            var userProfile = Path.Combine(prefix, "drive_c", "users", PrefixUserName);

            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["USERPROFILE"] = userProfile,
                ["APPDATA"] = Path.Combine(userProfile, "AppData", "Roaming"),
                ["LOCALAPPDATA"] = Path.Combine(userProfile, "AppData", "Local"),
                ["MyDocuments"] = Path.Combine(userProfile, "Documents"),
            };
        }

        /// <summary>
        /// Gets the local path of the Wine prefix the game's actions run in on this host
        /// </summary>
        /// <returns>The prefix, or null when the game doesn't run through a Windows compatibility runtime on this host</returns>
        public static string GetPrefix(Models.Manifest.Game manifest, string installDirectory)
        {
            // Windows games run natively on Windows, and the prefix only exists elsewhere
            if (OperatingSystem.IsWindows() || manifest == null || string.IsNullOrWhiteSpace(installDirectory))
                return null;

            var shims = CompatibilityResolver.GetShims(manifest);

            if (shims.Count == 0)
                return null;

            var actions = (manifest.Actions ?? [])
                .OrderByDescending(a => a.Type == ActionType.Primary)
                .ThenBy(a => a.SortOrder);

            foreach (var action in actions)
            {
                // Actions without a platform are always wrapped by a shim with a command template
                var shim = action.Platforms == RuntimePlatform.None
                    ? shims.FirstOrDefault(s => s.HasCommandTemplate)
                    : CompatibilityResolver.GetBridge(action.Platforms, shims);

                if (shim == null)
                    continue;

                // Only a runtime for Windows games has a Windows user profile
                if (shim.GuestPlatforms != RuntimePlatform.None && !shim.GuestPlatforms.HasFlag(RuntimePlatform.Windows))
                    continue;

                var redistributable = manifest.Redistributables.First(r => r.Id == shim.RedistributableId);
                var prefix = GetPrefixOption(manifest, redistributable, action) ?? DefaultPrefix;

                return prefix.ExpandEnvironmentVariables(installDirectory);
            }

            return null;
        }

        /// <summary>
        /// Resolves the prefix option the same way the launch does: default → per-game → per-action → the player's own
        /// </summary>
        private static string GetPrefixOption(Models.Manifest.Game manifest, Models.Manifest.Redistributable redistributable, Models.Manifest.Action action)
        {
            OptionSchema schema;

            try
            {
                schema = new DeserializerBuilder()
                    .WithNamingConvention(PascalCaseNamingConvention.Instance)
                    .WithTypeConverter(new OptionChoiceYamlConverter())
                    .IgnoreUnmatchedProperties()
                    .Build()
                    .Deserialize<OptionSchema>(redistributable.OptionSchema);
            }
            catch
            {
                return null;
            }

            var key = schema?.GetFlattenedOptions()
                .Where(o => o.Value.IsEnvironmentVariable)
                .Select(o => o.Key)
                .FirstOrDefault(k => k.Split('.').Last() == PrefixOptionName);

            if (key == null)
                return null;

            var value = schema.GetFlattenedOptions()[key].GetDefaultAsString();

            if (redistributable.Options != null && redistributable.Options.TryGetValue(key, out var gameValue))
                value = gameValue;

            if (!string.IsNullOrWhiteSpace(action?.OptionOverrides))
            {
                try
                {
                    var overrides = JsonSerializer.Deserialize<Dictionary<Guid, Dictionary<string, string>>>(action.OptionOverrides);

                    if (overrides != null && overrides.TryGetValue(redistributable.Id, out var actionValues) && actionValues.TryGetValue(key, out var actionValue))
                        value = actionValue;
                }
                catch (JsonException)
                {
                    // The launch logs unparseable overrides
                }
            }

            if (manifest.RedistributableOptions != null
                && manifest.RedistributableOptions.TryGetValue(redistributable.Id, out var playerValues)
                && playerValues != null
                && playerValues.TryGetValue(key, out var playerValue))
                value = playerValue;

            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }
}
