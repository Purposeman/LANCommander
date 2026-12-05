using System;
using System.IO;
using System.Linq;

namespace LANCommander.SDK.Helpers
{
    /// <summary>
    /// Finds where an archive entry belongs among the files already in a directory. On a case-sensitive file
    /// system, a mod with <c>System/Engine.u</c> over a game with <c>system/</c> would otherwise get a folder of
    /// its own, which the game never reads.
    /// </summary>
    public static class ExistingPathHelper
    {
        /// <summary>
        /// The relative path of <paramref name="entryKey"/> below <paramref name="root"/>, with each part that
        /// already exists there in another case spelled as it is on disk. Parts that don't exist are kept as
        /// they are. On Windows the path is returned unchanged, as its file system ignores case.
        /// </summary>
        public static string Resolve(string root, string entryKey)
            => Resolve(root, entryKey, OperatingSystem.IsWindows());

        internal static string Resolve(string root, string entryKey, bool caseInsensitiveFileSystem)
        {
            if (caseInsensitiveFileSystem || string.IsNullOrEmpty(entryKey))
                return entryKey;

            var isDirectory = entryKey.EndsWith('/') || entryKey.EndsWith('\\');
            var parts = entryKey.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            var current = root;
            var searching = Directory.Exists(root);

            for (var i = 0; i < parts.Length; i++)
            {
                if (searching && parts[i] != "." && parts[i] != "..")
                {
                    var exact = Path.Combine(current, parts[i]);

                    if (!File.Exists(exact) && !Directory.Exists(exact))
                    {
                        var existing = Directory.EnumerateFileSystemEntries(current)
                            .Select(Path.GetFileName)
                            .FirstOrDefault(name => string.Equals(name, parts[i], StringComparison.OrdinalIgnoreCase));

                        if (existing != null)
                            parts[i] = existing;
                    }
                }

                current = Path.Combine(current, parts[i]);
                searching = searching && Directory.Exists(current);
            }

            var resolved = string.Join('/', parts);

            return isDirectory ? resolved + '/' : resolved;
        }
    }
}
