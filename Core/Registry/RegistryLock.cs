using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

using log4net;

namespace CKAN
{
    /// <summary>CWAN fork: whether a registry's lock still has a holder</summary>
    public enum LockState
    {
        Free,
        Stale,
        Live,
        Unknown,
    }

    /// <summary>CWAN fork: why a lock isn't taken over</summary>
    public enum LockWhy
    {
        None,
        InUse,
        OldLock,
        OtherSystem,
        OtherComputer,
        NoAccess,
        NoWrite,
    }

    /// <summary>CWAN fork: what the text of a lock file says about its holder</summary>
    public sealed class LockRecord
    {
        private LockRecord(int pid, int version, string os, string host, string boot, string start)
        {
            Pid     = pid;
            Version = version;
            Os      = os;
            Host    = host;
            Boot    = boot;
            Start   = start;
        }

        public int    Pid     { get; }
        /// <summary>1: only the process id, as cwan.10 and older write it</summary>
        public int    Version { get; }
        public string Os      { get; }
        public string Host    { get; }
        public string Boot    { get; }
        public string Start   { get; }

        internal const string Marker = "cwan-lock 2";

        /// <returns>null for anything that is neither form, empty included</returns>
        public static LockRecord? Parse(string text)
        {
            if (Number(text.Trim()) is int only)
            {
                return new LockRecord(only, 1, "", "", "", "");
            }
            var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
            if (lines.Length < 2 || Number(lines[0]) is not int pid || lines[1] != Marker)
            {
                return null;
            }
            var values = new Dictionary<string, string>();
            foreach (var line in lines.Skip(2))
            {
                var eq = line.IndexOf('=');
                if (eq > 0)
                {
                    values[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
            }
            string Value(string key) => values.TryGetValue(key, out var v) ? v : "";
            return new LockRecord(pid, 2, Value("os"), Value("host"), Value("boot"), Value("start"));
        }

        private static int? Number(string text)
            => text.Length > 0 && text.All(c => c >= '0' && c <= '9')
               && int.TryParse(text, out int n)
                   ? n : (int?)null;
    }

    /// <summary>CWAN fork: what the lock's rules ask of the system, so tests can answer</summary>
    internal interface ILockProbe
    {
        string  Os     { get; }
        string  Host   { get; }
        string  BootId { get; }
        /// <summary>When a process started, in ticks since the boot, or null if unreadable</summary>
        string? StartOf(int pid);
        bool    Alive(int pid);
        void    Pause();
    }

    internal sealed class SystemLockProbe : ILockProbe
    {
        public string Os => Platform.IsWindows ? "windows"
                          : Platform.IsUnix    ? "linux"
                          :                      "other";

        public string Host => Environment.MachineName;

        public string BootId
            => Platform.IsWindows ? "" : Read("/proc/sys/kernel/random/boot_id")?.Trim() ?? "";

        public string? StartOf(int pid)
        {
            if (Platform.IsWindows || Read($"/proc/{pid}/stat") is not string stat)
            {
                return null;
            }
            // The name in parentheses may hold spaces; field 22 is the 20th after it
            var fields = stat.Substring(stat.LastIndexOf(')') + 1)
                             .Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return fields.Length > 19 ? fields[19] : null;
        }

        public bool Alive(int pid)
        {
            try
            {
                Process.GetProcessById(pid).Dispose();
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public void Pause() => Thread.Sleep(300);

        private static string? Read(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception exc) when (exc is IOException || exc is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// CWAN fork: the registry's lock file, and when one that is there may be taken over.
    ///
    /// Known limits: a CWAN in a sandbox with its own process ids sharing the folder looks
    /// gone; two Wine prefixes on one Linux PC don't refuse each other's opens.
    /// Neither is a way we ship CWAN.
    ///
    /// A /proc mounted with hidepid hides the holder like a sandbox does; a holder that is a
    /// zombie counts as open until its parent ends; a host name that changes while CWAN is open
    /// makes the lock undecided (asked, not taken over); on Mono, after "Open anyway" on a holder
    /// that was alive, that holder's exit deletes the newcomer's lock file by name.
    /// </summary>
    public static class RegistryLock
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(RegistryLock));

        internal static ILockProbe Probe = new SystemLockProbe();

        /// <summary>Make the lock file and keep it open; disposing the stream deletes it</summary>
        /// <exception cref="RegistryInUseKraken">Someone has it, or nobody can tell</exception>
        internal static FileStream Acquire(string path)
        {
            // Built before the file is made, so it is empty only between two system calls
            var record = System.Text.Encoding.ASCII.GetBytes(OwnRecord(Probe));
            for (var attempt = 0; attempt < 2; ++attempt)
            {
                try
                {
                    log.DebugFormat("Trying to create lock file: {0}", Platform.FormatPath(path));
                    var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                                                FileShare.None, 512, FileOptions.DeleteOnClose);
                    try
                    {
                        stream.Write(record, 0, record.Length);
                        stream.Flush();
                    }
                    catch (Exception exc) when (exc is IOException
                                                || exc is UnauthorizedAccessException)
                    {
                        // Made but not written (disk full): give it back
                        stream.Dispose();
                        throw new RegistryInUseKraken(path, inner_exception: exc,
                                                      state: LockState.Unknown, why: LockWhy.NoWrite);
                    }
                    log.DebugFormat("Lock file created: {0}", Platform.FormatPath(path));
                    return stream;
                }
                catch (IOException) when (File.Exists(path))
                {
                    log.DebugFormat("Lock file found at {0}", Platform.FormatPath(path));
                }
                catch (Exception exc) when (exc is IOException
                                            || exc is UnauthorizedAccessException)
                {
                    if (attempt == 0)
                    {
                        // Its holder closed it as we looked, or Windows hasn't finished deleting it
                        log.DebugFormat("Lock file can't be made and isn't there, trying once more: {0}",
                                        Platform.FormatPath(path));
                        Probe.Pause();
                        continue;
                    }
                    // Not there, so it can't be made
                    throw new RegistryInUseKraken(path, inner_exception: exc,
                                                  state: LockState.Unknown, why: LockWhy.NoWrite);
                }

                var (state, why, rec, text) = Inspect(path);
                switch (state)
                {
                    case LockState.Free:
                        break;

                    case LockState.Stale:
                        DeleteUnchanged(path, text);
                        break;

                    default:
                        throw new RegistryInUseKraken(path, state: state, why: why, holder: rec);
                }
            }
            // Someone else took it in between
            throw new RegistryInUseKraken(path);
        }

        /// <summary>The text is compared first, so two CWANs don't delete each other's new lock</summary>
        private static void DeleteUnchanged(string path, string text)
        {
            if (!StillSays(path, text))
            {
                return;
            }
            try
            {
                log.InfoFormat("Deleting stale lock file at {0}", Platform.FormatPath(path));
                File.Delete(path);
            }
            catch (Exception exc) when (exc is IOException || exc is UnauthorizedAccessException)
            {
                throw new RegistryInUseKraken(path, inner_exception: exc,
                                              state: LockState.Unknown, why: LockWhy.NoWrite);
            }
        }

        private static bool StillSays(string path, string text)
        {
            try
            {
                return File.Exists(path) && ReadShared(path) == text;
            }
            catch (Exception exc) when (exc is IOException || exc is UnauthorizedAccessException)
            {
                // Gone or held by now, which the next attempt sees
                return false;
            }
        }

        internal static (LockState State, LockWhy Why, LockRecord? Record, string Text) Inspect(string path)
        {
            if (!File.Exists(path))
            {
                return (LockState.Free, LockWhy.None, null, "");
            }
            try
            {
                var text = ReadShared(path);
                var rec  = LockRecord.Parse(text);
                if (rec == null)
                {
                    // Its holder may just be writing it
                    Probe.Pause();
                    text = ReadShared(path);
                    rec  = LockRecord.Parse(text);
                }
                var (state, why) = Judge(rec, Probe);
                return (state, why, rec, text);
            }
            catch (Exception exc) when (exc is FileNotFoundException
                                        || exc is DirectoryNotFoundException)
            {
                return (LockState.Free, LockWhy.None, null, "");
            }
            catch (IOException)
            {
                // On Windows, and within one process on Mono, this is the holder's FileShare.None
                return (LockState.Live, LockWhy.InUse, null, "");
            }
            catch (UnauthorizedAccessException)
            {
                return (LockState.Unknown, LockWhy.NoAccess, null, "");
            }
        }

        private static string ReadShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }

        /// <param name="rec">The file's record, null if it holds none even on a second read</param>
        /// <param name="p">The system this CWAN runs on</param>
        internal static (LockState State, LockWhy Why) Judge(LockRecord? rec, ILockProbe p)
        {
            var stale = (LockState.Stale, LockWhy.None);
            if (rec == null)
            {
                return stale;
            }
            if (rec.Version == 1)
            {
                return p.Alive(rec.Pid) ? (LockState.Unknown, LockWhy.OldLock) : stale;
            }
            // We could open the file, and a living Windows CWAN refuses that
            if (rec.Os == "windows" && p.Os == "windows")
            {
                return stale;
            }
            if (!string.Equals(rec.Host, p.Host, StringComparison.OrdinalIgnoreCase))
            {
                return (LockState.Unknown, LockWhy.OtherComputer);
            }
            if (rec.Os != p.Os)
            {
                return (LockState.Unknown, LockWhy.OtherSystem);
            }
            if (p.Os == "linux" && rec.Boot.Length > 0 && p.BootId.Length > 0)
            {
                // Written before the last restart
                if (rec.Boot != p.BootId)
                {
                    return stale;
                }
                if (rec.Start.Length > 0)
                {
                    // Gone, or its id is another program's by now
                    return p.StartOf(rec.Pid) == rec.Start ? (LockState.Live, LockWhy.InUse) : stale;
                }
            }
            return p.Alive(rec.Pid) ? (LockState.Unknown, LockWhy.OldLock) : stale;
        }

        /// <summary>Remove a lock nobody can decide about, on the player's word</summary>
        /// <exception cref="IOException">Still held</exception>
        /// <exception cref="UnauthorizedAccessException">Not allowed</exception>
        public static void Break(string path)
        {
            File.Delete(path);
        }

        private static string OwnRecord(ILockProbe p)
        {
            int pid;
            using (var self = Process.GetCurrentProcess())
            {
                pid = self.Id;
            }
            return $"{pid}\n{LockRecord.Marker}\nos={p.Os}\nhost={p.Host}\nboot={p.BootId}\nstart={p.StartOf(pid) ?? ""}\n";
        }
    }
}
