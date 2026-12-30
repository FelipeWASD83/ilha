using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Ilha.Leme;

/// <summary>
/// The server of \\.\pipe\{App}.Panel.{session}, the channel another program of the same person (Leme) uses to read this
/// one and to ask for what is on a closed list. One JSON per line; the contract is in leme/docs/contrato-dos-apps.md.
/// "watch" keeps the connection, and gets the whole state again each time it changes. It costs nothing while nobody asks.
/// </summary>
internal sealed class PanelPipe : IDisposable
{
    public const int Version = 1;
    const int Places = 6, LineMs = 3000, Longest = 64 * 1024;

    readonly string _name;
    readonly Func<JsonObject> _state;
    readonly Func<JsonObject, string> _obey;
    readonly Func<Func<string>, Task<string>> _run;
    readonly CancellationTokenSource _stop = new();
    readonly object _gate = new();
    TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int _watching;
    bool _first = true;

    public static string NameHere(string app)
    {
        using var me = Process.GetCurrentProcess();
        return $"{app}.Panel.{me.SessionId}";
    }

    /// <param name="state">the state, without "v" and "ok"</param>
    /// <param name="obey">does what was asked; "" when it did, or why not</param>
    /// <param name="run">runs the two of them where the program keeps its state</param>
    public PanelPipe(string name, Func<JsonObject> state, Func<JsonObject, string> obey, Func<Func<string>, Task<string>> run)
    {
        (_name, _state, _obey, _run) = (name, state, obey, run);
        _ = Task.Run(Loop);
    }

    /// <summary>Somebody has its panel open right now.</summary>
    public bool Watched => Volatile.Read(ref _watching) > 0;

    /// <summary>Something may have changed: who is watching gets the state, if it did.</summary>
    public void Changed()
    {
        if (!Watched) return;
        lock (_gate)
        {
            _changed.TrySetResult();
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    string Tell(string why)
    {
        var o = why == "" ? _state() : new JsonObject { ["why"] = why };
        (o["v"], o["ok"]) = (Version, why == "");
        return o.ToJsonString();
    }

    /// <summary>What to answer to a line. Only what is on the list does anything.</summary>
    internal string Answer(string line, out bool watch)
    {
        watch = false;
        string why;
        try
        {
            if (JsonNode.Parse(line) is not JsonObject o) return Tell("bad");
            if (o["v"] is not JsonValue v || !v.TryGetValue(out int version) || version != Version) return Tell("unknown");
            string order = Text(o, "do");
            watch = order == "watch";
            why = watch ? "" : _obey(o);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException) { why = "bad"; }
        return Tell(why);
    }

    public static string Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : "";

    NamedPipeServerStream Make()
    {
        var me = WindowsIdentity.GetCurrent().User!;
        var rules = new PipeSecurity();
        rules.SetOwner(me);
        rules.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        rules.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
        // the first one makes sure nobody took the name before
        var options = PipeOptions.Asynchronous | (_first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        var s = NamedPipeServerStreamAcl.Create(_name, PipeDirection.InOut, Places, PipeTransmissionMode.Byte, options, 4096, 4096, rules);
        _first = false;
        return s;
    }

    async Task Loop()
    {
        int failures = 0;
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? s = null;
            try
            {
                s = Make();
                await s.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                failures = 0;
                var taken = s;
                s = null;
                _ = Task.Run(() => Serve(taken));
            }
            catch (OperationCanceledException) { s?.Dispose(); return; }
            catch (Exception e)
            {
                s?.Dispose();
                // all places taken is normal for a moment; anything else is told once
                if (failures++ == 5) Log.Escrever($"leme: the pipe did not open ({e.GetType().Name}: {e.Message})");
                try { await Task.Delay(failures < 5 ? 100 : 10_000, _stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    async Task Serve(NamedPipeServerStream s)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(LineMs);
            if (await Line(s, limit.Token).ConfigureAwait(false) is not { } line) return;
            bool watch = false;
            Task next;
            lock (_gate) next = _changed.Task;
            var answer = await _run(() => Answer(line, out watch)).WaitAsync(limit.Token).ConfigureAwait(false);
            if (watch) { await Watch(s, answer, next).ConfigureAwait(false); return; }
            await Write(s, answer, limit.Token).ConfigureAwait(false);
            // closing first would throw away what was not read yet: the other side closes
            await Line(s, limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or TimeoutException) { }
        catch (Exception e) { Log.Escrever("leme: order from outside: " + e); }
        finally { s.Dispose(); }
    }

    async Task Watch(NamedPipeServerStream s, string last, Task changed)
    {
        Interlocked.Increment(ref _watching);
        try
        {
            using var limit = new CancellationTokenSource(LineMs);
            await Write(s, last, limit.Token).ConfigureAwait(false);
            // nothing else is expected on this line: anything that comes, or its end, ends it
            var gone = s.ReadAsync(new byte[1], _stop.Token).AsTask();
            while (true)
            {
                if (await Task.WhenAny(gone, changed).ConfigureAwait(false) == gone) return;
                lock (_gate) changed = _changed.Task;
                var now = await _run(() => Tell("")).ConfigureAwait(false);
                if (now == last) continue;
                last = now;
                using var again = new CancellationTokenSource(LineMs);
                await Write(s, now, again.Token).ConfigureAwait(false);
            }
        }
        finally { Interlocked.Decrement(ref _watching); }
    }

    static async Task Write(Stream s, string line, CancellationToken stop)
    {
        await s.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), stop).ConfigureAwait(false);
        await s.FlushAsync(stop).ConfigureAwait(false);
    }

    /// <summary>One line, or null when the other side left or wrote too much.</summary>
    static async Task<string?> Line(Stream s, CancellationToken stop)
    {
        var all = new List<byte>();
        var some = new byte[4096];
        while (true)
        {
            int n = await s.ReadAsync(some, stop).ConfigureAwait(false);
            if (n == 0) return null;
            int end = Array.IndexOf(some, (byte)'\n', 0, n);
            all.AddRange(new ArraySegment<byte>(some, 0, end < 0 ? n : end));
            if (all.Count > Longest) return null;
            if (end >= 0) return Encoding.UTF8.GetString(all.ToArray());
        }
    }

    public void Dispose() => _stop.Cancel();
}
