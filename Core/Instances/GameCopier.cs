using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using log4net;

using CKAN.IO;

namespace CKAN.Instances
{
    public readonly struct CopyProgress
    {
        public CopyProgress(long bytesDone, long bytesTotal, string? currentFile)
        {
            BytesDone   = bytesDone;
            BytesTotal  = bytesTotal;
            CurrentFile = currentFile;
        }

        public readonly long    BytesDone;
        public readonly long    BytesTotal;
        public readonly string? CurrentFile;

        public int Percent => BytesTotal <= 0 ? 100
                                              : (int)Math.Min(100, BytesDone * 100 / BytesTotal);
    }

    /// <summary>
    /// CWAN fork: copies a game folder file by file, with no hard links or symlinks (D28).
    /// Symlinked folders in the source are copied as real folders.
    /// </summary>
    public static class GameCopier
    {
        /// <summary>
        /// List what a copy of <paramref name="fromDir"/> would hold
        /// </summary>
        /// <param name="fromDir">Folder to copy</param>
        /// <param name="skip">Relative paths (forward slashes) to leave out, with everything below them</param>
        public static GameFileList Plan(string fromDir, IReadOnlyCollection<string> skip)
        {
            var list = new GameFileList();
            Walk(new DirectoryInfo(fromDir), "", skip, list, 0);
            return list;
        }

        /// <summary>
        /// Copy the planned files into a folder that doesn't exist yet or is empty.
        /// If anything fails or the copy is cancelled, what was copied is removed again,
        /// and a folder this created is deleted.
        /// </summary>
        public static void Copy(string                  fromDir,
                                string                  toDir,
                                GameFileList            plan,
                                IProgress<CopyProgress>? progress,
                                CancellationToken       cancel)
        {
            var created = !Directory.Exists(toDir);
            if (!created && Directory.EnumerateFileSystemEntries(toDir).Any())
            {
                throw new PathErrorKraken(toDir, string.Format(Properties.Resources.GameCopierTargetNotEmpty,
                                                               Platform.FormatPath(toDir)));
            }
            long total = plan.TotalBytes;
            long done  = 0;
            try
            {
                Directory.CreateDirectory(toDir);
                foreach (var dir in plan.Directories)
                {
                    Directory.CreateDirectory(Path.Combine(toDir, dir));
                }
                foreach (var file in plan.Files)
                {
                    cancel.ThrowIfCancellationRequested();
                    var dest = Path.Combine(toDir, file.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(Path.Combine(fromDir, file.Path), dest, false);
                    done += file.Size;
                    progress?.Report(new CopyProgress(done, total, file.Path));
                }
            }
            catch
            {
                log.WarnFormat("Copy to {0} failed or was cancelled, removing what was copied", toDir);
                RemovePartial(toDir, created);
                throw;
            }
        }

        /// <summary>
        /// Copy a folder tree that isn't game files (saves), skipping nothing
        /// </summary>
        /// <returns>Number of files copied</returns>
        public static int CopyTree(string fromDir, string toDir)
        {
            int count = 0;
            Directory.CreateDirectory(toDir);
            foreach (var dir in Directory.EnumerateDirectories(fromDir, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(toDir, RelPath(fromDir, dir)));
            }
            foreach (var file in Directory.EnumerateFiles(fromDir, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(toDir, RelPath(fromDir, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, false);
                ++count;
            }
            return count;
        }

        public static bool IsSkipped(string relPath, IEnumerable<string> skip)
            => skip.Any(s => relPath.Equals(s, Platform.PathComparison)
                             || relPath.StartsWith(s.TrimEnd('/') + "/", Platform.PathComparison));

        private static void Walk(DirectoryInfo dir, string rel, IReadOnlyCollection<string> skip,
                                 GameFileList list, int depth)
        {
            if (depth > 64)
            {
                // A symlink loop; a real game folder is nowhere near this deep
                throw new IOException(string.Format(Properties.Resources.GameCopierTooDeep,
                                                    Platform.FormatPath(dir.FullName)));
            }
            foreach (var entry in dir.EnumerateFileSystemInfos()
                                     .OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                var entryRel = rel.Length == 0 ? entry.Name : $"{rel}/{entry.Name}";
                if (IsSkipped(entryRel, skip))
                {
                    continue;
                }
                if (entry is DirectoryInfo sub)
                {
                    list.Directories.Add(entryRel);
                    Walk(sub, entryRel, skip, list, depth + 1);
                }
                else if (entry is FileInfo fi)
                {
                    list.Files.Add(new GameFileEntry(entryRel, fi.Length));
                }
            }
        }

        private static void RemovePartial(string toDir, bool created)
        {
            try
            {
                if (created)
                {
                    Directory.Delete(toDir, true);
                }
                else
                {
                    foreach (var entry in new DirectoryInfo(toDir).EnumerateFileSystemInfos())
                    {
                        if (entry is DirectoryInfo d)
                        {
                            d.Delete(true);
                        }
                        else
                        {
                            entry.Delete();
                        }
                    }
                }
            }
            catch (Exception exc)
            {
                log.Error($"Could not remove the partial copy at {toDir}", exc);
            }
        }

        private static string RelPath(string root, string path)
            => CKANPathUtils.ToRelative(CKANPathUtils.NormalizePath(path),
                                        CKANPathUtils.NormalizePath(root));

        private static readonly ILog log = LogManager.GetLogger(typeof(GameCopier));
    }
}
