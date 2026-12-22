using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Ilha.Claude;

namespace Ilha.Tempo;

/// <summary>
/// What another program of the same person (Orla) may ask of the clocks, one JSON per line in UTF-8:
///   {"v":1,"do":"list"}
///   {"v":1,"do":"timer","ms":600000,"name":"pasta"}
///   {"v":1,"do":"pause|resume|stop","what":"timer","ids":[3]}
///   {"v":1,"do":"start|pause|resume|stop","what":"stopwatch|pomodoro"}, plus "lap" (stopwatch) and "skip" (pomodoro)
/// The answer always brings every clock as it is afterwards. `ok` false means that nothing changed, and `why` says it:
/// "full", "running", "paused", "none", "bad" or "unknown". Nothing here does what a click on the card would not do.
/// </summary>
internal static class ClockProtocol
{
    public const int Version = 1;

    /// <summary>Does what the line asks. `changed`: the clocks have to be saved and drawn again.</summary>
    public static string Answer(Relogios r, ConfigTempo cfg, long now, string line, out bool changed)
    {
        changed = false;
        int made = 0;
        string why;
        try { why = Obey(r, cfg, now, line, ref made); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException) { why = "bad"; }
        changed = why == "";
        if (why == Listed) why = "";
        return Tell(r, cfg, now, why, made);
    }

    // a list is an answer without a change
    private const string Listed = "-";

    private static string Obey(Relogios r, ConfigTempo cfg, long now, string line, ref int made)
    {
        if (JsonNode.Parse(line) is not JsonObject o) return "bad";
        if (Number(o, "v") != Version) return "unknown";
        string order = Text(o, "do"), what = Text(o, "what");
        switch (order)
        {
            case "list": return Listed;
            case "timer":
                if (Number(o, "ms") is not long ms || ms < 1000 || ms > Interpretador.MaximoMs) return "bad";
                if (r.E.Timers.Count >= Relogios.MaximoTimers) return "full";
                made = r.NovoTimer(ms, Name(Text(o, "name")), now).Id;
                return "";
        }
        return what switch
        {
            "timer" => Timers(r, now, order, Ids(o)),
            "pomodoro" => Pomodoro(r, cfg, now, order, Name(Text(o, "name"))),
            "stopwatch" => Stopwatch(r, cfg, now, order),
            _ => "unknown",
        };
    }

    private static string Timers(Relogios r, long now, string order, List<int> ids)
    {
        if (order is not ("pause" or "resume" or "stop")) return "unknown";
        var found = r.E.Timers.Where(t => ids.Contains(t.Id)).ToList();
        if (found.Count == 0) return "none";
        if (order == "stop")
        {
            foreach (var t in found) r.Cancelar(t.Id);
            return "";
        }
        bool pause = order == "pause";
        found.RemoveAll(t => t.Pausado == pause);
        if (found.Count == 0) return pause ? "paused" : "running";
        foreach (var t in found) r.Alternar(t, now);
        return "";
    }

    private static string Pomodoro(Relogios r, ConfigTempo cfg, long now, string order, string name)
    {
        if (order == "start")
        {
            if (r.E.Pomodoro != null) return "running";
            return r.Criar(new Pedido(TipoPedido.Pomodoro, 0, name), now, cfg) == null ? "" : "bad";
        }
        if (order is not ("pause" or "resume" or "stop" or "skip")) return "unknown";
        if (r.E.Pomodoro is not { } p) return "none";
        if (order == "stop") r.CancelarPomodoro();
        else if (order == "skip") r.PularFase(now, cfg);
        else if (p.Pausado == (order == "pause")) return p.Pausado ? "paused" : "running";
        else r.AlternarPomodoro(now);
        return "";
    }

    private static string Stopwatch(Relogios r, ConfigTempo cfg, long now, string order)
    {
        var c = r.E.Cronometro;
        switch (order)
        {
            // starting one that is paused goes on with it, as typing "cron" does
            case "start": return c is { Rodando: true } ? "running" : r.Criar(new Pedido(TipoPedido.Cronometro, 0, ""), now, cfg) == null ? "" : "bad";
            case "pause" or "resume" or "stop" or "lap" when c == null: return "none";
            case "stop": r.ZerarCronometro(); return "";
            case "lap": return r.Volta(now) ? "" : "paused";
            case "pause" or "resume":
                if (c!.Rodando != (order == "pause")) return c.Rodando ? "running" : "paused";
                r.AlternarCronometro(now);
                return "";
            default: return "unknown";
        }
    }

    private static string Tell(Relogios r, ConfigTempo cfg, long now, string why, int made)
    {
        var timers = new JsonArray();
        foreach (var t in r.E.Timers)
            timers.Add(new JsonObject { ["id"] = t.Id, ["name"] = t.Nome, ["left"] = Relogios.Restante(t, now), ["paused"] = t.Pausado });
        var o = new JsonObject { ["v"] = Version, ["ok"] = why == "", ["why"] = why, ["id"] = made, ["timers"] = timers };
        if (r.E.Pomodoro is { } p)
            o["pomodoro"] = new JsonObject
            {
                ["phase"] = p.Fase switch { Fase.Foco => "focus", Fase.Pausa => "break", _ => "long_break" },
                ["left"] = Relogios.Restante(p, now), ["paused"] = p.Pausado,
                ["round"] = CicloPomodoro.NumeroDoFoco(p.Fase, p.FocosFeitos, cfg.FocosAteLonga), ["of"] = cfg.FocosAteLonga,
            };
        if (r.E.Cronometro is { } c)
            o["stopwatch"] = new JsonObject { ["elapsed"] = Relogios.Decorrido(c, now), ["running"] = c.Rodando, ["laps"] = c.Voltas.Count };
        return o.ToJsonString();
    }

    private static string Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : "";
    private static long? Number(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out long n) ? n : null;
    private static List<int> Ids(JsonObject o) =>
        o["ids"] is JsonArray a ? a.OfType<JsonValue>().Select(v => v.TryGetValue(out int n) ? n : 0).Where(n => n > 0).ToList() : new();

    /// <summary>One line, without what would break the drawing, as long as a typed one can be.</summary>
    private static string Name(string s)
    {
        var sb = new StringBuilder();
        foreach (var rune in s.EnumerateRunes())
        {
            var kind = Rune.GetUnicodeCategory(rune);
            bool space = kind is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.LineSeparator
                or System.Globalization.UnicodeCategory.ParagraphSeparator || Rune.IsWhiteSpace(rune);
            // marks that turn the text around stay out; the joiner of an emoji is one of them and stays
            if (!space && kind == System.Globalization.UnicodeCategory.Format && rune.Value != 0x200D) continue;
            string piece = space ? " " : rune.ToString();
            if (space && (sb.Length == 0 || sb[^1] == ' ')) continue;
            if (sb.Length + piece.Length > Interpretador.NomeMaximo) break;
            sb.Append(piece);
        }
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// The server of \\.\pipe\Ilha.Clock.{session}: only this person, only from this PC. One line in, one line out, and it
/// costs nothing while nobody asks. `answer` runs on a pool thread and gives null when the clocks are gone.
/// </summary>
internal sealed class ClockPipe : IDisposable
{
    private const int Places = 4, LineMs = 3000;

    private readonly string _name;
    private readonly Func<string, CancellationToken, Task<string?>> _answer;
    private readonly CancellationTokenSource _stop = new();
    private bool _first = true;

    public static string NameHere()
    {
        using var me = Process.GetCurrentProcess();
        return "Ilha.Clock." + me.SessionId;
    }

    public ClockPipe(string name, Func<string, CancellationToken, Task<string?>> answer)
    {
        (_name, _answer) = (name, answer);
        _ = Task.Run(Loop);
    }

    private NamedPipeServerStream Make()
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

    private async Task Loop()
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
                if (failures++ == 5) Log.Escrever($"timer: the pipe did not open ({e.GetType().Name}: {e.Message})");
                try { await Task.Delay(failures < 5 ? 100 : 10_000, _stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task Serve(NamedPipeServerStream s)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(LineMs);
            var line = await ProtocoloPermissao.LerLinha(s, limit.Token).ConfigureAwait(false);
            if (line == null || await _answer(line, limit.Token).ConfigureAwait(false) is not { } answer) return;
            await ProtocoloPermissao.Escrever(s, answer, limit.Token).ConfigureAwait(false);
            // closing first would throw away what was not read yet: the other side closes
            await ProtocoloPermissao.LerLinha(s, limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        catch (Exception e) { Log.Escrever("timer: order from outside: " + e); }
        finally { s.Dispose(); }
    }

    public void Dispose() => _stop.Cancel();
}
