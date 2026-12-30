using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
    /// Known limits: two Wine prefixes on one Linux PC don't refuse each other's opens; on a
    /// disk without flock a CWAN in a sandbox with its own process ids looks gone. Neither is
    /// a way we ship CWAN.
    ///
    /// A holder that is a zombie counts as open until its parent ends; a host name that
    /// changes while CWAN is open makes the lock undecided (asked, not taken over); a disk
    /// without flock is decided the old way, by the record alone; without /proc (a bare
    /// chroot) flock is no use either, and there a clean exit leaves the file, which the next
    /// start takes over or asks about.
    /// </summary>
    public static class RegistryLock
    {
        private static readonly ILog log = LogManager.GetLogger(typeof(RegistryLock));

        internal static ILockProbe Probe = new SystemLockProbe();

        /// <summary>How often Acquire looks again before it says someone else has the lock</summary>
        private const int Tries = 4;

        /// <summary>How often Acquire waits for a file that is neither there nor makeable</summary>
        private const int Waits = 2;

        /// <summary>How often Acquire waits for a file that is there but can't be opened at all</summary>
        private const int Pendings = 5;

        /// <summary>
        /// True on Windows, which answers "access denied" for a file that is being deleted: it
        /// stays in its folder, and no one can open it, until the last program that has it open
        /// lets go. Tests set it to walk that path on Linux.
        /// </summary>
        internal static bool PendingDeletes = Platform.IsWindows;

        /// <summary>For tests: called before the lock file is made (CreateNew) or read (Open), to refuse it</summary>
        internal static Action<FileMode>? Opening;

        /// <summary>Make the lock file and keep it open; disposing the stream deletes it</summary>
        /// <exception cref="RegistryInUseKraken">Someone has it, or nobody can tell</exception>
        internal static FileStream Acquire(string path)
        {
            // Built before the file is made, so it is empty only between two system calls
            var record = System.Text.Encoding.ASCII.GetBytes(OwnRecord(Probe));
            Exception? cantDelete = null;
            var waits = 0;
            // Waits for a file that is being deleted don't use up the tries
            var pending = 0;
            for (var attempt = 0; attempt < Tries + pending; ++attempt)
            {
                try
                {
                    log.DebugFormat("Trying to create lock file: {0}", Platform.FormatPath(path));
                    var stream = Create(path);
                    if (stream != null)
                    {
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
                    // Made, but a CWAN that looked at it in that instant holds it: it is theirs
                }
                catch (IOException) when (File.Exists(path))
                {
                    log.DebugFormat("Lock file found at {0}", Platform.FormatPath(path));
                }
                catch (UnauthorizedAccessException) when (PendingDeletes && File.Exists(path))
                {
                    // There, and Windows won't open it: it is being deleted (its holder is closing,
                    // or another newcomer removed a leftover). Not a folder we can't write in
                    if (pending < Pendings)
                    {
                        log.DebugFormat("Lock file is being deleted, looking again: {0}",
                                        Platform.FormatPath(path));
                        ++pending;
                        Probe.Pause();
                        continue;
                    }
                    // Still so: the look below says what can be said about it
                }
                catch (Exception exc) when (exc is IOException
                                            || exc is UnauthorizedAccessException)
                {
                    if (waits < Waits && !(exc is DirectoryNotFoundException))
                    {
                        // Its holder closed it as we looked, or Windows hasn't finished deleting it
                        log.DebugFormat("Lock file can't be made and isn't there, trying once more: {0}",
                                        Platform.FormatPath(path));
                        ++waits;
                        Probe.Pause();
                        continue;
                    }
                    // Not there, so it can't be made
                    throw new RegistryInUseKraken(path, inner_exception: exc,
                                                  state: LockState.Unknown, why: LockWhy.NoWrite);
                }

                if (FileLock.Usable)
                {
                    var (taken, again) = TakeOver(path, record);
                    if (taken != null)
                    {
                        return taken;
                    }
                    if (again)
                    {
                        continue;
                    }
                }

                var (state, why, rec, text) = Inspect(path);
                if (PendingDeletes && why == LockWhy.NoAccess && pending < Pendings)
                {
                    // Windows: most likely being deleted, see above. The next look finds it
                    // gone, or someone's new lock; only a file that stays unreadable is said so
                    log.DebugFormat("Lock file can't be opened, looking again: {0}",
                                    Platform.FormatPath(path));
                    ++pending;
                    Probe.Pause();
                    continue;
                }
                switch (state)
                {
                    case LockState.Free:
                        break;

                    case LockState.Stale:
                        // Not an error yet: on Windows this is how the slower of two CWANs
                        // finds that the faster one has made its lock, and the next look says so
                        cantDelete = DeleteUnchanged(path, text);
                        break;

                    default:
                        throw new RegistryInUseKraken(path, state: state, why: why, holder: rec);
                }
            }
            if (cantDelete != null && Inspect(path).State == LockState.Stale)
            {
                // Still there, still nobody's, and it can't be removed
                throw new RegistryInUseKraken(path, inner_exception: cantDelete,
                                              state: LockState.Unknown, why: LockWhy.NoWrite);
            }
            // Someone else took it in between
            throw new RegistryInUseKraken(path);
        }

        /// <returns>null if the file was made but another CWAN got hold of it first (Linux only)</returns>
        private static FileStream? Create(string path)
        {
            if (!FileLock.Usable)
            {
                // Windows refuses every other open while this is open, and deletes it when we end
                Opening?.Invoke(FileMode.CreateNew);
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                                      FileShare.None, 512, FileOptions.DeleteOnClose);
            }
            var stream = new HeldLockFile(path, FileMode.CreateNew);
            switch (FileLock.Take(stream))
            {
                case FileLock.Result.Busy:
                    stream.Dispose();
                    return null;

                default:
                    // Got, or this disk has no such locks and the record alone must do
                    stream.Ours = true;
                    return stream;
            }
        }

        /// <summary>
        /// Linux: take a lock file that is there without removing it. The system gives the
        /// file's lock (flock) to one process only and takes it back when that process ends,
        /// however it ends, so of two CWANs that find the same leftover only one gets it.
        /// </summary>
        /// <returns>
        /// The held file; or Again = true to start over (the file went away);
        /// or neither, to decide the old way (no locks on this disk, or no right to write the file)
        /// </returns>
        /// <exception cref="RegistryInUseKraken">Someone has it, or nobody can tell</exception>
        private static (FileStream? Taken, bool Again) TakeOver(string path, byte[] record)
        {
            HeldLockFile stream;
            try
            {
                stream = new HeldLockFile(path, FileMode.Open);
            }
            catch (Exception exc) when (exc is FileNotFoundException
                                        || exc is DirectoryNotFoundException)
            {
                return (null, true);
            }
            catch (IOException)
            {
                // Held another way (.NET's own lock on Linux, a test's FileShare.None)
                throw new RegistryInUseKraken(path);
            }
            catch (UnauthorizedAccessException)
            {
                return (null, false);
            }
            var done = false;
            try
            {
                if (LockRecord.Parse(ReadAll(stream)) == null)
                {
                    // An older CWAN may just be writing it. Waited out before the file's lock
                    // is taken, and what counts is read after
                    Probe.Pause();
                }
                var held = FileLock.Take(stream);
                if (held == FileLock.Result.None)
                {
                    return (null, false);
                }
                var rec = LockRecord.Parse(ReadAll(stream));
                var (state, why) = Judge(rec, Probe);
                if (held == FileLock.Result.Busy && state != LockState.Unknown)
                {
                    // Its holder is alive, whatever the record says so far
                    throw new RegistryInUseKraken(path, holder: rec);
                }
                if (state != LockState.Stale)
                {
                    throw new RegistryInUseKraken(path, state: state, why: why, holder: rec);
                }
                log.InfoFormat("Taking over stale lock file at {0}", Platform.FormatPath(path));
                try
                {
                    stream.SetLength(0);
                    stream.Position = 0;
                    stream.Write(record, 0, record.Length);
                    stream.Flush();
                }
                catch (Exception exc) when (exc is IOException || exc is UnauthorizedAccessException)
                {
                    throw new RegistryInUseKraken(path, inner_exception: exc,
                                                  state: LockState.Unknown, why: LockWhy.NoWrite);
                }
                if (!FileLock.StillNamed(stream, path))
                {
                    // Removed by name while we looked (its holder closing): not the lock any more
                    return (null, true);
                }
                stream.Ours = true;
                done = true;
                return (stream, false);
            }
            catch (IOException)
            {
                // The file opened but can't be read: on a network disk (SMB) the holder's lock
                // refuses the read. The same answer as Inspect gives
                throw new RegistryInUseKraken(path);
            }
            catch (UnauthorizedAccessException)
            {
                throw new RegistryInUseKraken(path, state: LockState.Unknown, why: LockWhy.NoAccess);
            }
            finally
            {
                if (!done)
                {
                    stream.Dispose();
                }
            }
        }

        private static string ReadAll(FileStream stream)
        {
            stream.Position = 0;
            var bytes = new byte[4096];
            var have  = 0;
            int got;
            while (have < bytes.Length
                   && (got = stream.Read(bytes, have, bytes.Length - have)) > 0)
            {
                have += got;
            }
            return System.Text.Encoding.UTF8.GetString(bytes, 0, have);
        }

        /// <summary>The text is compared first, so two CWANs don't delete each other's new lock</summary>
        /// <returns>What stopped the delete, or null</returns>
        private static Exception? DeleteUnchanged(string path, string text)
        {
            if (!StillSays(path, text))
            {
                return null;
            }
            try
            {
                log.InfoFormat("Deleting stale lock file at {0}", Platform.FormatPath(path));
                File.Delete(path);
                if (Platform.IsWindows && File.Exists(path))
                {
                    // Deleted, but it stays until everyone who has it open lets go (always in Wine,
                    // on Windows on disks like FAT). The others looking at it wait here too
                    Probe.Pause();
                }
                return null;
            }
            catch (Exception exc) when (exc is IOException || exc is UnauthorizedAccessException)
            {
                return exc;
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
            Opening?.Invoke(FileMode.Open);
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
            // Another CWAN may have taken the game while the question was open
            if (Inspect(path).State == LockState.Live)
            {
                throw new IOException($"Still held: {path}");
            }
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

    /// <summary>
    /// CWAN fork: the lock file as Linux holds it. Closing it removes the file only if it is
    /// ours and still the file of that name.
    /// </summary>
    internal sealed class HeldLockFile : FileStream
    {
        public HeldLockFile(string path, FileMode mode)
            : base(path, mode, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 512)
        {
            this.path = path;
#if !NETFRAMEWORK
            // .NET (not Mono) takes a shared flock on every file it opens on Linux. Kept, it
            // would stop the file's maker, or whoever takes it over, from getting the lock for
            // as long as anyone else is looking at the file. A real holder still refuses the open
            FileLock.Unlock(this);
#endif
        }

        /// <summary>True once this CWAN holds the lock, so closing removes the file</summary>
        public bool Ours { get; set; }

        protected override void Dispose(bool disposing)
        {
            // Not from the finalizer: the handle may be gone by then, and a file left is taken over
            if (Ours && disposing)
            {
                Ours = false;
                try
                {
                    // Before the close, which gives the system's lock back
                    if (FileLock.StillNamed(this, path))
                    {
                        File.Delete(path);
                    }
                }
                catch (Exception exc) when (exc is IOException
                                            || exc is UnauthorizedAccessException
                                            || exc is ObjectDisposedException)
                {
                }
            }
            base.Dispose(disposing);
        }

        private readonly string path;
    }

    /// <summary>
    /// CWAN fork: Linux's own lock on an open file (flock). One process gets it, the system
    /// takes it back when that process ends however it ends, and a program started by CWAN
    /// doesn't inherit it. FileStream.Lock is no use here: Mono maps it to fcntl locks, which
    /// are lost as soon as the same process closes any other stream on the file.
    /// </summary>
    internal static class FileLock
    {
        public enum Result
        {
            Got,
            Busy,
            None,
        }

        /// <summary>False on Windows (the system refuses a second open there) and on macOS</summary>
        public static bool Usable => Platform.IsUnix && !Off;

        /// <summary>For tests: decide as if this disk had no locks</summary>
        internal static bool Off;

        public static Result Take(FileStream stream)
        {
            try
            {
                var fd = stream.SafeFileHandle.DangerousGetHandle().ToInt32();
                for (var i = 0; i < 5; ++i)
                {
                    if (flock(fd, LOCK_EX | LOCK_NB) == 0)
                    {
                        // No use without the way to tell that the file is still the named one
                        return NameOf(fd) != null ? Result.Got : Result.None;
                    }
                    switch (Marshal.GetLastWin32Error())
                    {
                        case EWOULDBLOCK:
                            return Result.Busy;
                        case EINTR:
                            continue;
                        default:
                            return Result.None;
                    }
                }
                return Result.None;
            }
            catch (Exception exc) when (exc is DllNotFoundException
                                        || exc is EntryPointNotFoundException)
            {
                return Result.None;
            }
        }

#if !NETFRAMEWORK
        private const int LOCK_UN = 8;

        /// <summary>Give back whatever lock this open file has</summary>
        public static void Unlock(FileStream stream)
        {
            if (!Usable)
            {
                return;
            }
            try
            {
                flock(stream.SafeFileHandle.DangerousGetHandle().ToInt32(), LOCK_UN);
            }
            catch (Exception exc) when (exc is DllNotFoundException
                                        || exc is EntryPointNotFoundException)
            {
            }
        }
#endif

        /// <summary>
        /// Whether the open file is still the one the path names. Linux says so in
        /// /proc/self/fd: a removed file reads "name (deleted)", or ".nfs..." on a network disk.
        /// </summary>
        public static bool StillNamed(FileStream stream, string path)
        {
            try
            {
                return NameOf(stream.SafeFileHandle.DangerousGetHandle().ToInt32()) is string now
                       && now.EndsWith("/" + Path.GetFileName(path), StringComparison.Ordinal)
                       && File.Exists(path);
            }
            catch (Exception exc) when (exc is DllNotFoundException
                                        || exc is EntryPointNotFoundException)
            {
                return false;
            }
        }

        private static string? NameOf(int fd)
        {
            var buf = new byte[4096];
            var len = readlink($"/proc/self/fd/{fd}", buf, new IntPtr(buf.Length)).ToInt64();
            return len > 0 && len < buf.Length ? System.Text.Encoding.UTF8.GetString(buf, 0, (int)len)
                                               : null;
        }

        private const int LOCK_EX     = 2;
        private const int LOCK_NB     = 4;
        private const int EINTR       = 4;
        private const int EWOULDBLOCK = 11;

        [DllImport("libc", SetLastError = true)]
        private static extern int flock(int fd, int operation);

        [DllImport("libc", SetLastError = true)]
        private static extern IntPtr readlink(string path, byte[] buf, IntPtr size);
    }
}
