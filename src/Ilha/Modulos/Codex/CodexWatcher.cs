using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Ilha.Extras;
using Microsoft.Win32.SafeHandles;

namespace Ilha.Codex;

/// <summary>
/// Finds the threads that Codex has open, app and terminal alike, and follows their rollouts. Nothing has to be set up:
/// Codex (August 2026 on) keeps one lock file for each open thread in ~/.codex/thread-writer-locks, held by the program
/// that has it, and the conversation in ~/.codex/sessions. Both folders are watched by events, only what is new is read,
/// and nothing in them is ever written. With no Codex on the PC it is one quiet watch on the user's folder.
/// </summary>
internal sealed class CodexWatcher : IDisposable
{
    private sealed class OpenThread
    {
        public required string Id { get; init; }
        public required double At { get; init; }
        public RolloutTail? Tail;
        public bool SearchedAll, Met;
    }

    private const int SETTLE_MS = 100, LATE_MS = 1000;

    private readonly string _locks, _sessions;
    private readonly Action<string, double, List<RolloutLine>> _lines;
    private readonly Action<string> _closed;
    private readonly Dictionary<string, OpenThread> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly Timer _scan;
    private readonly SteadyWatcher _locksWatch, _sessionsWatch;
    private volatile bool _refresh;
    private bool _stopped;

    /// <param name="lines">What a thread wrote, on a pool thread: its id, when it was opened, the lines.</param>
    /// <param name="closed">Nobody has the thread open any more. Always after its last lines.</param>
    /// <param name="name">Who it works for, in the log.</param>
    public CodexWatcher(string home, Action<string, double, List<RolloutLine>> lines, Action<string> closed, string name = "codex")
    {
        _locks = Path.Combine(home, "thread-writer-locks");
        _sessions = Path.Combine(home, "sessions");
        _lines = lines;
        _closed = closed;
        _scan = new Timer(_ =>
        {
            // on this thread an exception would take the whole island down
            try { Scan(); }
            catch (Exception e) { Log.Escrever($"{name}: pastas não lidas: {e.Message}"); }
        }, null, Timeout.Infinite, Timeout.Infinite);
        _locksWatch = new SteadyWatcher(name, _locks, "*.lock", NotifyFilters.FileName, _ => Soon());
        _sessionsWatch = new SteadyWatcher(name, _sessions, "rollout-*.jsonl", NotifyFilters.FileName, Appeared, subfolders: true);
        Soon();
    }

    /// <summary>Where Codex keeps its things: the folder in the settings, else CODEX_HOME, else ~/.codex.</summary>
    public static string HomeOf(string configured)
    {
        string home = Environment.ExpandEnvironmentVariables(configured ?? "").Trim();
        if (home.Length == 0) home = (Environment.GetEnvironmentVariable("CODEX_HOME") ?? "").Trim();
        return home.Length > 0 ? home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    }

    /// <summary>
    /// Looks at the locks and the rollouts again. The module asks for it now and then while a turn goes on: a program that
    /// dies leaves its lock file behind, and that is no event.
    /// </summary>
    public void Check()
    {
        _refresh = true;
        Soon();
    }

    /// <summary>For the self test: threads open, threads followed, and rollouts on a disk that cannot tell of a write.</summary>
    internal (int Open, int Followed, int Slow) Counts
    {
        get { lock (_lock) return (_open.Count, _open.Values.Count(o => o.Tail is { Closed: false }), _open.Values.Count(o => o.Tail is { Closed: false, Told: false })); }
    }

    private void Soon()
    {
        try { _scan.Change(SETTLE_MS, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>A rollout was created or came back from its compressed form. Null = events may have been lost.</summary>
    private void Appeared(FileSystemEventArgs? e)
    {
        if (e == null)
        {
            lock (_lock) foreach (var o in _open.Values) o.SearchedAll = false;
            Soon();
            return;
        }
        if (e.ChangeType == WatcherChangeTypes.Deleted || ThreadOf(e.FullPath) is not { } id) return;
        lock (_lock)
        {
            if (_stopped) return;
            if (!_open.TryGetValue(id, out var o)) Soon();
            else if (o.Tail is null or { Lost: true }) Follow(o, e.FullPath);
        }
    }

    private void Scan()
    {
        var gone = new List<string>();
        lock (_lock)
        {
            if (_stopped) return;
            Dictionary<string, double> held;
            bool late;
            try { held = Held(out late); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            if (late) _scan.Change(LATE_MS, Timeout.Infinite);
            foreach (var o in _open.Values.ToList())
            {
                // the same thread with another time was closed and opened again
                if (held.TryGetValue(o.Id, out double at) && at == o.At) continue;
                _open.Remove(o.Id);
                o.Tail?.Finish();
                gone.Add(o.Id);
            }
            // told in here, before the threads below begin to tell theirs
            foreach (string id in gone) _closed(id);
            if (_refresh) foreach (var o in _open.Values) o.Tail?.Refresh();
            _refresh = false;
            foreach (var (id, at) in held)
            {
                if (!_open.TryGetValue(id, out var o)) _open[id] = o = new OpenThread { Id = id, At = at };
                if (o.Tail is null or { Lost: true } && Find(o) is { } path) Follow(o, path);
            }
        }
    }

    private void Follow(OpenThread o, string path)
    {
        o.Tail?.Dispose();
        o.Tail = new RolloutTail(path, lines =>
        {
            // the first line says whose thread it is; one that nobody talks to is not followed
            if (!o.Met && lines[0] is { Kind: LineKind.Meta, Personal: false }) return false;
            o.Met = true;
            _lines(o.Id, o.At, lines);
            return true;
        });
    }

    // ------------------------------------------------------------------ files

    /// <summary>The threads that some program has open, with the time it opened each one.</summary>
    /// <param name="late">A lock file was just made and nobody has it yet: that takes a moment on a busy PC.</param>
    private Dictionary<string, double> Held(out bool late)
    {
        late = false;
        var held = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(_locks)) return held;
        foreach (string path in Directory.EnumerateFiles(_locks, "*.lock"))
        {
            // the folder has a lock of its own too (.coordination.lock)
            string id = Path.GetFileNameWithoutExtension(path);
            if (!Guid.TryParseExact(id, "D", out _)) continue;
            var made = File.GetLastWriteTimeUtc(path);
            if (FileLock.IsHeld(path)) held[id] = (made - DateTime.UnixEpoch).TotalSeconds;
            else late |= (DateTime.UtcNow - made).Duration() < TimeSpan.FromSeconds(5);
        }
        return held;
    }

    /// <summary>The thread of a rollout-(date)-(id).jsonl.</summary>
    private static string? ThreadOf(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        return name.Length > 36 && path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name[^36..], "D", out _) ? name[^36..] : null;
    }

    /// <summary>
    /// When a thread began, from its id (UUID version 7: the first 48 bits are the time). Null = it does not say: an older
    /// kind of id, or a time that cannot be (48 bits go past the last year a date can have).
    /// </summary>
    internal static DateTime? Began(string id)
    {
        if (id[14] != '7') return null;
        long at = Convert.ToInt64(id[..8] + id[9..13], 16);
        if (at > DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds()) return null;
        var began = DateTime.UnixEpoch.AddMilliseconds(at);
        return began.Year >= 2025 ? began : null;
    }

    /// <summary>The rollout of a thread: in the folder of the day it began. A thread with nothing said yet has none.</summary>
    private string? Find(OpenThread o)
    {
        string name = $"rollout-*-{o.Id}.jsonl";
        var began = Began(o.Id);
        if (began is { } first)
            foreach (int days in new[] { 0, -1, 1 })
            {
                string day = first.ToLocalTime().AddDays(days).ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);
                if (Newest(Path.Combine(_sessions, day), name, SearchOption.TopDirectoryOnly) is { } path) return path;
            }
        // a new one cannot be anywhere else, and the others are looked for everywhere only once
        if (o.SearchedAll || began > DateTime.UtcNow.AddDays(-1)) return null;
        o.SearchedAll = true;
        return Newest(_sessions, name, SearchOption.AllDirectories);
    }

    private static string? Newest(string folder, string name, SearchOption depth)
    {
        if (!Directory.Exists(folder)) return null;
        try { return Directory.EnumerateFiles(folder, name, depth).MaxBy(Path.GetFileName, StringComparer.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_stopped) return;
            _stopped = true;
            foreach (var o in _open.Values) o.Tail?.Dispose();
            _open.Clear();
        }
        _locksWatch.Dispose();
        _sessionsWatch.Dispose();
        _scan.Dispose();
    }
}

/// <summary>Whether some program holds the lock of a file, without trying to take it: nobody waits because of this.</summary>
internal static unsafe class FileLock
{
    private const int ERROR_LOCK_VIOLATION = 33;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle file, byte* buffer, int size, int* read, NativeOverlapped* overlapped);

    public static bool IsHeld(string path)
    {
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte one;
            int read;
            return !ReadFile(file, &one, 1, &read, null) && Marshal.GetLastPInvokeError() == ERROR_LOCK_VIOLATION;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>
/// Whether Codex started a program: the one question about an approval that its files do not answer. Only the list of
/// processes and, for the ones that came from Codex, when they began.
/// </summary>
internal static class CodexPrograms
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

    public static bool StartedSince(double since) => StartedSince(Processos.WithParents(), CreatedAt, since);

    internal static bool StartedSince(IReadOnlyList<(uint Pid, uint Parent, string Exe)> all, Func<uint, double?> createdAt, double since)
    {
        // the core, its sandbox and its command runner are all codex-something.exe
        var family = all.Where(p => p.Exe.StartsWith("codex", StringComparison.OrdinalIgnoreCase)).Select(p => p.Pid).ToHashSet();
        // it runs somewhere this list does not reach: no way to tell, so nothing is said about approvals
        if (family.Count == 0) return true;
        for (int before = 0; before != family.Count;)
        {
            before = family.Count;
            foreach (var p in all)
                if (p.Pid != 0 && family.Contains(p.Parent)) family.Add(p.Pid);
        }
        // one that cannot be asked (the sandbox runs as another user) may be the command
        return family.Any(pid => createdAt(pid) is not { } at || at >= since);
    }

    internal static double? CreatedAt(uint pid)
    {
        IntPtr p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (p == IntPtr.Zero) return null;
        try { return GetProcessTimes(p, out long created, out _, out _, out _) ? (DateTime.FromFileTimeUtc(created) - DateTime.UnixEpoch).TotalSeconds : null; }
        finally { Nativo.CloseHandle(p); }
    }
}
