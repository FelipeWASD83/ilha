using System;
using System.IO;
using System.Threading;

namespace Ilha;

/// <summary>
/// A FileSystemWatcher that outlives its folder. While the folder does not exist, it watches the nearest parent that
/// does (only for folder names) and walks down as the missing ones appear; when the folder is deleted, or the system
/// drops the watch, it starts over. Nothing is polled: a program that is not installed costs nothing until the day it is
/// (only a drive that is not there, like a network one at logon, is looked for again, once a minute).
/// </summary>
internal sealed class SteadyWatcher : IDisposable
{
    private readonly string _folder, _filter, _name;
    private readonly bool _subfolders;
    private readonly NotifyFilters _notify;
    private readonly int _buffer;
    private readonly Action<FileSystemEventArgs?> _changed;
    private readonly object _lock = new();
    private readonly Timer _again;
    private FileSystemWatcher? _watcher;
    private bool _there, _closed, _complained;
    // when the watch was set, and how long the last wait before setting it again was
    private long _setAt;
    private int _pause;

    /// <param name="name">Who it works for, in the log.</param>
    /// <param name="changed">
    /// On a system thread, for every event. Null = the folder has just appeared, or events may have been lost: look at
    /// everything in it again. It is not called for the folder being there at the start.
    /// </param>
    public SteadyWatcher(string name, string folder, string filter, NotifyFilters notify, Action<FileSystemEventArgs?> changed, bool subfolders = false, int buffer = 8192)
    {
        _name = name;
        _folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        _filter = filter;
        _notify = notify;
        _changed = changed;
        _subfolders = subfolders;
        _buffer = buffer;
        _again = new Timer(_ => Arm(false), null, Timeout.Infinite, Timeout.Infinite);
        Arm(true);
    }

    /// <summary>The folder exists and is being watched.</summary>
    public bool Watching { get { lock (_lock) return _there && _watcher != null; } }

    private void Arm(bool first)
    {
        bool tell = false;
        lock (_lock)
        {
            if (_closed) return;
            Drop();
            _there = false;
            try
            {
                // one round per missing folder that appears while the watch is being set
                do Drop();
                while (!(_there = WatchFolder()) && !WaitForParent());
                tell = _there && !first;
                _complained = false;
            }
            // all of them: on the timer's thread an exception would take the whole island down
            catch (Exception e)
            {
                // gone in between (tries again soon) or not allowed (said once, tried again every minute)
                Drop();
                bool gone = !Directory.Exists(_folder);
                if (!gone && !_complained) Log.Escrever($"{_name}: não deu para vigiar a pasta: {e.Message}");
                _complained |= !gone;
                if (gone) _pause = NextPause(_pause, 0);
                _again.Change(gone ? _pause : LONGEST_PAUSE, Timeout.Infinite);
            }
        }
        if (tell) Tell(null);
    }

    /// <summary>False = the folder is not there.</summary>
    private bool WatchFolder()
    {
        if (!Directory.Exists(_folder)) return false;
        var w = new FileSystemWatcher(_folder, _filter) { NotifyFilter = _notify, IncludeSubdirectories = _subfolders, InternalBufferSize = _buffer };
        _watcher = w;
        w.Changed += (_, e) => Tell(e);
        w.Created += (_, e) => Tell(e);
        w.Deleted += (_, e) => Tell(e);
        w.Renamed += (_, e) => Tell(e);
        w.Error += (_, e) =>
        {
            // more events at once than the buffer holds: some were lost, and the watch goes on
            if (e.GetException() is InternalBufferOverflowException) Tell(null);
            // Windows dropped the watch, or the folder was deleted and the watch died with it
            else if (Directory.Exists(_folder)) Restart(e.GetException().Message);
            else Again(SHORTEST_PAUSE);
        };
        _setAt = Environment.TickCount64;
        w.EnableRaisingEvents = true;
        return true;
    }

    /// <summary>Waits for the next missing folder on the way down. False = it appeared while the watch was being set: look again.</summary>
    private bool WaitForParent()
    {
        string missing = _folder;
        string? parent = Path.GetDirectoryName(missing);
        while (parent != null && !Directory.Exists(parent)) { missing = parent; parent = Path.GetDirectoryName(parent); }
        // the drive itself is not there: nothing to watch
        if (parent == null) { _again.Change(LONGEST_PAUSE, Timeout.Infinite); return true; }
        var w = new FileSystemWatcher(parent, Path.GetFileName(missing)) { NotifyFilter = NotifyFilters.DirectoryName, IncludeSubdirectories = false };
        _watcher = w;
        w.Created += (_, _) => Again(50);
        w.Renamed += (_, _) => Again(50);
        w.Error += (_, e) => { if (e.GetException() is InternalBufferOverflowException) Again(50); else Restart(null); };
        _setAt = Environment.TickCount64;
        w.EnableRaisingEvents = true;
        return !Directory.Exists(missing);
    }

    private const int SHORTEST_PAUSE = 100, LONGEST_PAUSE = 60_000;

    /// <summary>
    /// How long to wait before setting a watch that died: right away when it had been working, and longer each time for one
    /// that dies as soon as it is set (a disk that does not tell of changes), so it never becomes a loop.
    /// </summary>
    internal static int NextPause(int last, long lasted) =>
        lasted >= 10_000 || last < SHORTEST_PAUSE ? SHORTEST_PAUSE : Math.Min(last * 2, LONGEST_PAUSE);

    /// <summary>The watch died with the folder still there.</summary>
    private void Restart(string? why)
    {
        lock (_lock)
        {
            _pause = NextPause(_pause, Environment.TickCount64 - _setAt);
            // said once, not at every try
            if (why != null && _pause == SHORTEST_PAUSE) Log.Escrever($"{_name}: a vigia da pasta recomeçou: {why}");
            Again(_pause);
        }
    }

    private void Again(int ms)
    {
        lock (_lock) if (!_closed) _again.Change(ms, Timeout.Infinite);
    }

    private void Drop()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void Tell(FileSystemEventArgs? e)
    {
        if (_closed) return;
        try { _changed(e); }
        catch (Exception ex) { Log.Escrever($"{_name}: vigia da pasta: {ex.Message}"); }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _closed = true;
            Drop();
        }
        _again.Dispose();
    }
}
