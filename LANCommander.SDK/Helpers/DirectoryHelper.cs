using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace LANCommander.SDK.Helpers
{
    public static class DirectoryHelper
    {
        /// <summary>
        /// Deletes the empty directories in a directory, and the directory itself when it ends up empty.
        /// Links are never followed: a Wine prefix inside a game's directory links z: to the root of the
        /// file system, and following it would delete every empty directory the user can write to.
        /// </summary>
        public static void DeleteEmptyDirectories(string directory)
        {
            if (!String.IsNullOrWhiteSpace(directory) && Directory.Exists(directory) && !IsLink(directory))
            {
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(directory))
                        DeleteEmptyDirectories(dir);

                    var entries = Directory.EnumerateFileSystemEntries(directory);

                    if (!entries.Any())
                    {
                        try
                        {
                            Directory.Delete(directory, true);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        /// <summary>Whether a directory is a symbolic link or, on Windows, a junction</summary>
        private static bool IsLink(string directory)
        {
            try
            {
                return new DirectoryInfo(directory).Attributes.HasFlag(FileAttributes.ReparsePoint);
            }
            catch
            {
                // When in doubt, leave it alone
                return true;
            }
        }

        /// <summary>
        /// A directory's contents without following links: the directories to create, the files to copy and
        /// the links to recreate. A Wine prefix links z: to the root of the file system, so following links
        /// would take in the whole file system.
        /// </summary>
        public static DirectoryTree GetTree(string root)
        {
            var tree = new DirectoryTree();

            void Walk(string directory)
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    var attributes = File.GetAttributes(entry);

                    if (attributes.HasFlag(FileAttributes.ReparsePoint))
                        tree.Links.Add(entry);
                    else if (attributes.HasFlag(FileAttributes.Directory))
                    {
                        tree.Directories.Add(entry);
                        Walk(entry);
                    }
                    else
                        tree.Files.Add(entry);
                }
            }

            Walk(root);

            return tree;
        }

        /// <summary>
        /// Recreates a link from one directory in another. A link pointing into the old directory with a full
        /// path is pointed at the same place in the new one; other targets are kept as they are.
        /// </summary>
        public static void CopyLink(string link, string oldRoot, string newRoot)
        {
            var info = new FileInfo(link);
            var target = info.LinkTarget
                ?? throw new IOException($"{link} is not a symbolic link and can't be recreated");

            var oldRootWithSeparator = Path.TrimEndingDirectorySeparator(oldRoot) + Path.DirectorySeparatorChar;

            if (Path.IsPathRooted(target) && target.StartsWith(oldRootWithSeparator, StringComparison.Ordinal))
                target = Path.Combine(newRoot, Path.GetRelativePath(oldRoot, target));

            var destination = Path.Combine(newRoot, Path.GetRelativePath(oldRoot, link));

            if (info.Attributes.HasFlag(FileAttributes.Directory))
                Directory.CreateSymbolicLink(destination, target);
            else
                File.CreateSymbolicLink(destination, target);
        }

        public class DirectoryTree
        {
            public List<string> Directories { get; } = new();
            public List<string> Files { get; } = new();
            public List<string> Links { get; } = new();
        }

        public static int DeletePartialExtraction(string destination, IEnumerable<string> createdFiles, bool removeDestinationIfEmpty = false)
        {
            if (String.IsNullOrWhiteSpace(destination) || createdFiles == null)
                return 0;

            var root = NormalizeDirectory(destination);
            var deleted = 0;
            var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in createdFiles)
            {
                if (String.IsNullOrWhiteSpace(file))
                    continue;

                try
                {
                    if (!IsUnder(root, file))
                        continue;

                    if (File.Exists(file))
                    {
                        File.Delete(file);
                        deleted++;
                    }

                    var parent = Path.GetDirectoryName(file);

                    if (!String.IsNullOrWhiteSpace(parent))
                        parents.Add(parent);
                }
                catch
                {
                    // A file we cannot remove is not worth failing the cleanup over; the caller is
                    // already handling an install failure.
                }
            }

            // Deepest first, so a nested directory empties before its parent is considered.
            foreach (var parent in parents.OrderByDescending(d => d.Length))
            {
                var current = parent;

                while (!String.IsNullOrWhiteSpace(current) && IsUnder(root, current))
                {
                    try
                    {
                        if (!Directory.Exists(current) || Directory.EnumerateFileSystemEntries(current).Any())
                            break;

                        Directory.Delete(current);
                    }
                    catch
                    {
                        break;
                    }

                    current = Path.GetDirectoryName(current);
                }
            }

            if (removeDestinationIfEmpty)
            {
                try
                {
                    if (Directory.Exists(root) && !Directory.EnumerateFileSystemEntries(root).Any())
                        Directory.Delete(root);
                }
                catch
                {
                    // Leaving an empty directory behind is harmless.
                }
            }

            return deleted;
        }

        /// <summary>Whether <paramref name="path"/> sits strictly inside <paramref name="root"/>.</summary>
        private static bool IsUnder(string root, string path)
        {
            string candidate;

            try
            {
                candidate = NormalizeDirectory(path);
            }
            catch
            {
                return false;
            }

            return candidate.Length > root.Length
                   && candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                   && (candidate[root.Length] == Path.DirectorySeparatorChar
                       || candidate[root.Length] == Path.AltDirectorySeparatorChar);
        }

        private static string NormalizeDirectory(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        public static bool IsDirectoryWritable(string path)
        {
            try
            {
                Directory.CreateDirectory(path);

                var probeFile = Path.Combine(path, $".writetest.{Guid.NewGuid():N}.tmp");

                using (var fs = new FileStream(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }

                File.Delete(probeFile);

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void MoveContents(string source, string destination)
        {
            if (String.IsNullOrWhiteSpace(source))
                throw new ArgumentException("Source directory cannot be empty", nameof(source));
            
            if (String.IsNullOrWhiteSpace(destination))
                throw new ArgumentException("Destination directory cannot be empty", nameof(destination));

            if (!Directory.Exists(source))
                throw new DirectoryNotFoundException(source);
            
            MoveDirectoryRecursive(source, destination);
        }

        private static void MoveDirectoryRecursive(string source, string destination)
        {
            Directory.CreateDirectory(destination);

            foreach (var file in Directory.GetFiles(source))
            {
                var fileName = Path.GetFileName(file);
                var destinationFile = Path.Combine(destination, fileName);
                
                if (File.Exists(destinationFile))
                    BackupExistingFile(destinationFile);
                
                File.Move(file, destinationFile);
            }

            foreach (var directory in Directory.GetDirectories(source))
            {
                var directoryName = Path.GetFileName(directory);
                var destinationDirectory = Path.Combine(destination, directoryName);
                
                MoveDirectoryRecursive(directory, destinationDirectory);
                
                if (Directory.GetFileSystemEntries(directory).Length == 0)
                    Directory.Delete(directory, true);
            }
        }

        private static void BackupExistingFile(string destination)
        {
            var backupFile = destination + ".bak";
            
            if (File.Exists(backupFile))
                BackupExistingFile(backupFile);
            
            File.Move(destination, backupFile);
        }
    }
}
