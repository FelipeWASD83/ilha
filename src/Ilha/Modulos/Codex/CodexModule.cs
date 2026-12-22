using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Vortice.DirectWrite;

namespace Ilha.Codex;

/// <summary>
/// OpenAI's Codex on the island, app and terminal alike: what each open thread is doing, an alert when it finishes, asks
/// something or needs a permission. Everything comes from the files Codex itself writes (<see cref="CodexWatcher"/>), with
/// nothing to set up, no key, and nothing of Codex's changed. A module of its own instead of one more source for the Claude
/// one: that machine speaks of busy and idle sessions and its card is tied to the bridge with the Claude app, while Codex
/// tells turns and has no way in. On by default: without Codex on the PC it stays asleep until the day its folder appears.
/// </summary>
[Modulo("codex", "Codex", English = "Codex")]
internal sealed class CodexModule : Modulo
{
    /// <summary>While a turn goes on, how often to look whether its program is still there (seconds).</summary>
    private const double CHECK_EVERY = 30;

    private readonly CodexThreads _threads = new();
    private readonly CodexActivity _activity;
    private readonly System.Windows.Forms.Timer _clock = new();
    // the alerts that ask for the person (thread id -> alert), closed when the answer comes
    private readonly Dictionary<string, Alerta> _waiting = new();
    private ConfigCodex _cfg = new();
    private CodexWatcher? _watcher;
    private Action<Action> _onInterface = null!;
    private Action<Alerta> _show = null!, _close = null!;
    private int _generation;
    private double _checked;

    public CodexModule()
    {
        _activity = new CodexActivity(_threads);
        _clock.Tick += (_, _) => { _clock.Stop(); Tell(new CodexNews()); };
    }

    public override Type? TipoConfig => typeof(ConfigCodex);

    /// <summary>For the self test.</summary>
    internal CodexActivity Activity => _activity;

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    protected override void Iniciar(JsonObject cfg)
    {
        S.Ilha.Adicionar(_activity);
        Begin(Ler<ConfigCodex>(cfg), S.NaInterface, S.Ilha.Alertar, S.Ilha.FecharAlerta);
    }

    /// <summary>All of the module but the island: who runs things on the interface thread, who shows an alert and who closes it.</summary>
    internal void Begin(ConfigCodex cfg, Action<Action> onInterface, Action<Alerta> show, Action<Alerta> close)
    {
        _cfg = cfg;
        _onInterface = onInterface;
        _show = show;
        _close = close;
        Watch();
    }

    public override void ConfigMudou(JsonObject cfg)
    {
        string before = _cfg.Folder;
        _cfg = Ler<ConfigCodex>(cfg);
        if (_cfg.Folder == before) return;
        StopWatching();
        Watch();
        Tell(new CodexNews());
    }

    public override void Parar()
    {
        StopWatching();
        _clock.Dispose();
    }

    private void Watch()
    {
        int mine = ++_generation;
        _threads.Restart(Now());
        // what an old watcher still had on the way is dropped
        void Change(Func<CodexNews> change) => _onInterface(() => { if (mine == _generation) Tell(change()); });
        try
        {
            _watcher = new CodexWatcher(CodexWatcher.HomeOf(_cfg.Folder),
                (id, openedAt, lines) => Change(() => _threads.Apply(id, openedAt, lines, Now())),
                id => Change(() => _threads.Close(id)));
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
        {
            Log.Escrever("codex: a pasta não abriu: " + e.Message);
        }
    }

    private void StopWatching()
    {
        _generation++;
        _clock.Stop();
        _watcher?.Dispose();
        _watcher = null;
        foreach (var a in _waiting.Values) _close(a);
        _waiting.Clear();
    }

    private void Tell(CodexNews news)
    {
        double now = Now();
        news.Add(_threads.Tick(now, CodexPrograms.StartedSince));
        foreach (var (id, alert) in _waiting.ToList())
        {
            if (_threads.Get(id) is { NeedsPerson: true }) continue;
            _waiting.Remove(id);
            _close(alert);
        }
        foreach (var e in news.Finished)
            if (_cfg.AlertWhenFinished || e.Asked) _show(NewAlert(_activity, CodexText.Ended(e), CodexMark.Mood.Done, "claude"));
        foreach (var t in news.Waiting)
        {
            if (_waiting.Remove(t.Id, out var old)) _close(old);
            _show(_waiting[t.Id] = NewAlert(_activity, CodexText.Asks(t), CodexMark.Mood.Waiting, "alerta"));
        }
        foreach (var t in news.Asked) _show(NewAlert(_activity, CodexText.Asks(t), CodexMark.Mood.Waiting, "alerta"));
        _activity.Refresh();
        Schedule(now);
    }

    private void Schedule(double now)
    {
        _clock.Stop();
        double next = _threads.NextDeadline() ?? double.MaxValue;
        if (_threads.Working().Count > 0)
        {
            if (now >= _checked + CHECK_EVERY)
            {
                _checked = now;
                _watcher?.Check();
            }
            next = Math.Min(next, _checked + CHECK_EVERY);
        }
        if (next == double.MaxValue) return;
        _clock.Interval = (int)Math.Clamp((next - now) * 1000 + 50, 50, 3_600_000);
        _clock.Start();
    }

    /// <summary>With no flag of its own, so it keeps to the rules of every alert: competitive games, Do Not Disturb, full screen.</summary>
    internal static Alerta NewAlert(Atividade owner, (string Title, string Sub) words, CodexMark.Mood mood, string sound) => new()
    {
        Tipo = "codex",
        Som = sound,
        Dono = owner,
        Criar = p =>
        {
            var c = p.NovaCena(new Vector2(300, 52));
            new CodexMark(p, c, new Vector2(8, 10), 32).Show(mood);
            p.Desenho(c, Vector2.Zero, c.Tamanho, (dc, size) =>
            {
                p.Texto.Desenhar(dc, words.Title, new Vector2(56, 4), 17, Cor.Branco, largura: size.X - 56);
                p.Texto.Desenhar(dc, words.Sub, new Vector2(56, 28), 13, Cor.Secundario, FontWeight.Normal, largura: size.X - 56);
            });
            return c;
        },
    };

    public override string Autoteste() => CodexTests.Run();
}

public sealed class ConfigCodex
{
    [Label("Pasta do Codex", "Codex folder")]
    [Help("Vazio: a pasta .codex do seu usuário, ou a da variável CODEX_HOME. A ilha só lê o que está nela.",
        "Empty: the .codex folder of your user, or the one in the CODEX_HOME variable. The island only reads what is in it.")]
    [JsonPropertyName("pastaCodex")] public string Folder { get; set; } = "";

    [Label("Alertar ao terminar", "Alert when finished")]
    [Help("Pergunta e pedido de permissão avisam sempre.", "A question or a permission request always alerts.")]
    [JsonPropertyName("alertarAoTerminar")] public bool AlertWhenFinished { get; set; } = true;
}
