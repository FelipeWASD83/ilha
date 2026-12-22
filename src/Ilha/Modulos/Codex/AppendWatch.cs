using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Ilha.Codex;

/// <summary>
/// Says when somebody writes to a file that they keep open. A FileSystemWatcher does not: Windows only updates the
/// folder's entry when the file is closed, and Codex closes a rollout with the thread (measured on 22/12/2026: six
/// appends, no event). What does is a read oplock: the file system promises to tell this handle before what it read
/// changes, and does so at every write, without holding the writer. It is asked again after each time. Nothing is
/// polled and nothing is changed in the file.
/// </summary>
internal sealed unsafe class AppendWatch : IDisposable
{
    private const uint GENERIC_READ = 0x80000000, SHARE_ALL = 7, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint FSCTL_REQUEST_OPLOCK = 0x00090240;
    private const int ERROR_IO_PENDING = 997;
    private const nint STATUS_PENDING = 0x103;
    // one block that the system writes in while a request is out: OVERLAPPED, the request, the answer
    private const int REQUEST = 32, REQUEST_SIZE = 12, ANSWER = 48, ANSWER_SIZE = 24, BLOCK = 72;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, void* input, int inputSize, void* output, int outputSize, int* returned, NativeOverlapped* overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle file, NativeOverlapped* overlapped);

    private readonly SafeFileHandle _file;
    private readonly AutoResetEvent _told = new(false);
    private readonly RegisteredWaitHandle _wait;
    private readonly byte* _block;
    private bool _asked;
    private volatile bool _closed;

    /// <param name="written">On a pool thread, once for each <see cref="Arm"/> that was followed by a write.</param>
    public static AppendWatch? Open(string path, Action written)
    {
        var file = CreateFileW(path, GENERIC_READ, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (!file.IsInvalid) return new AppendWatch(file, written);
        file.Dispose();
        return null;
    }

    private AppendWatch(SafeFileHandle file, Action written)
    {
        _file = file;
        _block = (byte*)NativeMemory.AllocZeroed(BLOCK);
        _wait = ThreadPool.RegisterWaitForSingleObject(_told, (_, _) => { if (!_closed) written(); }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    private bool Waiting => _asked && Volatile.Read(ref ((NativeOverlapped*)_block)->InternalLow) == STATUS_PENDING;

    /// <summary>
    /// Asks to be told of the next write. Call it before reading: what is written during the reading is told too.
    /// False = this disk cannot tell (a network folder, some external disks): look again later.
    /// </summary>
    public bool Arm()
    {
        if (_closed) return false;
        // the last request is still out: nothing was written since
        if (Waiting) return true;
        new Span<byte>(_block, BLOCK).Clear();
        var overlapped = (NativeOverlapped*)_block;
        overlapped->EventHandle = _told.SafeWaitHandle.DangerousGetHandle();
        // REQUEST_OPLOCK_INPUT_BUFFER: version 1, its size, OPLOCK_LEVEL_CACHE_READ, REQUEST_OPLOCK_INPUT_FLAG_REQUEST
        *(ushort*)(_block + REQUEST) = 1;
        *(ushort*)(_block + REQUEST + 2) = REQUEST_SIZE;
        *(uint*)(_block + REQUEST + 4) = 1;
        *(uint*)(_block + REQUEST + 8) = 1;
        bool now = DeviceIoControl(_file, FSCTL_REQUEST_OPLOCK, _block + REQUEST, REQUEST_SIZE, _block + ANSWER, ANSWER_SIZE, null, overlapped);
        return _asked = !now && Marshal.GetLastPInvokeError() == ERROR_IO_PENDING;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _wait.Unregister(null);
        bool ours = true;
        if (Waiting)
        {
            // the block belongs to the system until it answers the cancelled request, which it does at once
            CancelIoEx(_file, (NativeOverlapped*)_block);
            ours = Settled(1000);
        }
        _file.Dispose();
        if (!ours) ours = Settled(1000);
        // better a few bytes lost than the system writing over somebody else's
        if (ours) NativeMemory.Free(_block);
        _told.Dispose();
    }

    private bool Settled(int ms)
    {
        long until = Environment.TickCount64 + ms;
        while (Waiting)
        {
            if (Environment.TickCount64 > until) return false;
            Thread.Sleep(0);
        }
        return true;
    }
}

/// <summary>
/// Follows one rollout while its thread is open: tells what is there and then each piece as Codex writes it. While the
/// thread is quiet it costs a handle.
/// </summary>
internal sealed class RolloutTail : IDisposable
{
    /// <summary>Codex writes in bursts: one look for all of it.</summary>
    public const int PAUSE_MS = 60;
    // only for a disk that cannot tell of a write: looks closer together while the file grows
    private const int SLOW_FROM_MS = 2000, SLOW_TO_MS = 15_000;

    private readonly string _path;
    private readonly RolloutFile _file;
    private readonly Func<List<RolloutLine>, bool> _lines;
    private readonly Timer _look;
    private readonly object _lock = new();
    private AppendWatch? _watch;
    private int _slow = SLOW_FROM_MS;
    private volatile bool _closed, _lost, _told = true;

    /// <summary>False = this disk cannot tell of a write, and the file is looked at from time to time.</summary>
    public bool Told => _told;
    /// <summary>The file is not there any more: another one may take its place.</summary>
    public bool Lost => _lost;
    public bool Closed => _closed;

    /// <param name="lines">On a pool thread, one call at a time and in the order of the file. False = enough of this file.</param>
    public RolloutTail(string path, Func<List<RolloutLine>, bool> lines)
    {
        _path = path;
        _file = new RolloutFile(path);
        _lines = lines;
        _look = new Timer(_ => Look(), null, Timeout.Infinite, Timeout.Infinite);
        Soon(0);
    }

    /// <summary>Looks without having been told to.</summary>
    public void Refresh() => Soon(0);

    /// <summary>Tells what is left and stops.</summary>
    public void Finish()
    {
        lock (_lock)
        {
            if (_closed) return;
            // whatever happens here, the thread is still told to be closed
            try { Read(); }
            catch (Exception e) { Log.Escrever("codex: conversa não lida: " + e.Message); }
            Dispose();
        }
    }

    private void Soon(int ms)
    {
        try { if (!_closed) _look.Change(ms, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    private void Look()
    {
        lock (_lock)
        {
            if (_closed) return;
            try
            {
                _watch ??= AppendWatch.Open(_path, () => Soon(PAUSE_MS));
                // before the reading: what is written during it is told too
                _told = _watch != null && _watch.Arm();
                bool news = Read();
                if (_told || _lost || _closed) return;
                _slow = news ? SLOW_FROM_MS : Math.Min(_slow * 2, SLOW_TO_MS);
                Soon(_slow);
            }
            catch (Exception e) { Log.Escrever("codex: conversa não lida: " + e.Message); }
        }
    }

    /// <summary>True = there was something new.</summary>
    private bool Read()
    {
        List<RolloutLine> lines;
        try { lines = _file.Read(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { _lost = true; return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Soon(SLOW_FROM_MS); return false; }
        if (lines.Count == 0) return false;
        if (!_lines(lines)) Dispose();
        return true;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_closed) return;
            _closed = true;
            _watch?.Dispose();
        }
        _look.Dispose();
    }
}
