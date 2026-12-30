using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Ilha.ContaGotas;
using Ilha.Focus;
using Ilha.Recorder;
using Ilha.Nota;
using Vortice.Direct2D1;
using Vortice.DirectWrite;

namespace Ilha.Leme;

/// <summary>
/// The control panel of the same person (Leme) sees the focus modes and the recorder, asks for them, for the note and
/// for the color picker, and has the island say what was changed there. The contract is in leme/docs/contrato-dos-apps.md.
/// While its panel is open the island keeps its own volume notice to itself: the panel already shows the volume.
/// </summary>
[Modulo("leme", "Leme (central de controle)", English = "Leme (control panel)")]
internal sealed class PanelModule : Modulo
{
    private PanelPipe? _pipe;
    private ConfigPanel _cfg = new();
    private Alerta? _shown;

    public override Type? TipoConfig => typeof(ConfigPanel);

    protected override void Iniciar(JsonObject cfg)
    {
        _cfg = Ler<ConfigPanel>(cfg);
        _pipe = new PanelPipe(PanelPipe.NameHere("Ilha"), () => PanelProtocol.State(Here()), Obey, OnInterface);
        PanelLink.Pipe = _pipe;
    }

    public override void ConfigMudou(JsonObject cfg) => _cfg = Ler<ConfigPanel>(cfg);

    public override void Parar()
    {
        PanelLink.Pipe = null;
        _pipe?.Dispose();
        _pipe = null;
        if (_shown != null) S.Ilha.FecharAlerta(_shown);
        _shown = null;
    }

    private Task<string> OnInterface(Func<string> what)
    {
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        S.NaInterface(() =>
        {
            try { done.TrySetResult(what()); }
            catch (Exception e) { done.TrySetException(e); }
        });
        return done.Task;
    }

    private static PanelSight Here() => new(
        FocoModule.Current is { } f ? f.Modes.Select(m => (m.Id, m.Name, f.Active?.Id == m.Id)).ToList() : new(),
        RecorderModule.Current != null, RecorderModule.Current?.Recording == true, ModuloNota.Current != null, ModuloContaGotas.Current != null);

    private string Obey(JsonObject o)
    {
        var asked = PanelProtocol.Understand(o, out string why);
        if (asked == null) return why;
        switch (asked.Do)
        {
            case "focus":
                if (FocoModule.Current is not { } focus) return "none";
                return focus.Set(asked.What, asked.On == true) ? "" : "none";
            case "tell":
                if (_cfg.Avisos) Tell(asked);
                return "";
        }
        // the ones that open something on the screen
        if (S.Config().Pausada || S.ContextoAtual() is { } c && (c.Competitivo || c.D3DExclusivo)) return "busy";
        switch (asked.Do)
        {
            case "record" when RecorderModule.Current is { } r: S.NaInterface(r.OpenVideo); return "";
            case "note" when ModuloNota.Current is { } n: S.NaInterface(n.Open); return "";
            case "dropper" when ModuloContaGotas.Current is { } d: S.NaInterface(d.Pick); return "";
            default: return "none";
        }
    }

    // ------------------------------------------------------------------ what was changed there

    private void Tell(PanelOrder o)
    {
        if (S.ContextoAtual().Competitivo) return;
        // the next one takes the place of the one on screen instead of waiting behind it
        if (_shown != null) S.Ilha.FecharAlerta(_shown);
        var (title, state) = PanelProtocol.Words(o);
        _shown = new Alerta
        {
            Tipo = "leme", Som = "", Segundos = 1.6f,
            // an answer to the person's own click: it shows with Do Not Disturb on, as Caps Lock does
            Importante = true,
            Criar = p => Scene(p, title, state, o.On != false),
        };
        S.Ilha.Alertar(_shown);
    }

    internal static Cena Scene(Palco p, string title, string state, bool lit)
    {
        var c = p.NovaCena(new Vector2(W, H));
        p.Desenho(c, Vector2.Zero, c.Tamanho, (dc, t) => Draw(p, dc, t, title, state, lit));
        return c;
    }

    private const float W = 300, H = 40;

    private static void Draw(Palco p, ID2D1DeviceContext dc, Vector2 t, string title, string state, bool lit)
    {
        var center = new Vector2(t.Y / 2, t.Y / 2);
        Icone.Circulo(dc, center, 16, Cor.Fraco);
        // three sliders, each stopped at its own place
        for (int i = 0; i < 3; i++)
        {
            float y = center.Y - 6 + i * 6, x = center.X + (i == 1 ? 3.5f : -3.5f);
            Icone.Linha(dc, new Vector2(center.X - 8, y), new Vector2(center.X + 8, y), 1.6f, lit ? Cor.Branco : Cor.Secundario, p.G.Fabrica);
            Icone.Circulo(dc, new Vector2(x, y), 2.4f, lit ? Cor.Branco : Cor.Secundario);
        }
        // what it is comes whole when it can; the state takes what is left
        float left = t.Y + 6, room = t.X - left - 8, right = 0;
        var m = p.Texto.Medir(title, 15, FontWeight.SemiBold);
        if (state.Length > 0)
        {
            var ms = p.Texto.Medir(state, 13, FontWeight.Medium);
            right = MathF.Min(ms.X, room - 12 - MathF.Min(m.X, room * 0.6f));
            p.Texto.Desenhar(dc, state, new Vector2(t.X - right - 8, (t.Y - ms.Y) / 2), 13, Cor.Secundario, FontWeight.Medium, largura: right + 2);
        }
        p.Texto.Desenhar(dc, title, new Vector2(left, (t.Y - m.Y) / 2), 15, Cor.Branco, FontWeight.SemiBold, largura: room - right - 8);
    }

    public override string Autoteste() => PanelTests.Run();
}

public sealed class ConfigPanel
{
    [Label("Avisar o que mudou pelo Leme", "Show what changed from Leme")]
    [Help("A ilha mostra por um instante o que você mudou na central de controle. O volume e o brilho nunca aparecem duas vezes.",
        "The island shows for a moment what you changed in the control panel. Volume and brightness never show twice.")]
    [JsonPropertyName("avisos")] public bool Avisos { get; set; } = true;
}

/// <summary>What the other modules know of the panel: whether it is open, and how to say that something changed.</summary>
internal static class PanelLink
{
    internal static PanelPipe? Pipe;
    public static bool Open => Pipe?.Watched == true;
    public static void Changed() => Pipe?.Changed();
}

internal sealed record PanelSight(List<(string Id, string Name, bool On)> Focus, bool Record, bool Recording, bool Note, bool Dropper);

internal sealed record PanelOrder(string Do, string What, string Name, bool? On);

/// <summary>The words of the channel, without the island.</summary>
internal static class PanelProtocol
{
    private static readonly string[] Told = { "output", "input", "hdr", "night", "quiet", "awake", "plan", "theme", "bluetooth", "device", "network" };

    public static JsonObject State(PanelSight s) => new()
    {
        ["focus"] = new JsonArray(s.Focus.Select(f => (JsonNode)new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["on"] = f.On }).ToArray()),
        ["record"] = s.Record, ["recording"] = s.Recording, ["note"] = s.Note, ["dropper"] = s.Dropper,
    };

    public static PanelOrder? Understand(JsonObject o, out string why)
    {
        why = "bad";
        string order = PanelPipe.Text(o, "do");
        bool? on = null;
        if (o["on"] is { } node)
        {
            if (node is not JsonValue v || !v.TryGetValue(out bool b)) return null;
            on = b;
        }
        switch (order)
        {
            case "focus":
                string id = PanelPipe.Text(o, "id");
                return id.Length > 0 && on != null ? new(order, id, "", on) : null;
            case "record" or "note" or "dropper":
                return new(order, "", "", null);
            case "tell":
                string what = PanelPipe.Text(o, "what");
                return Told.Contains(what) ? new(order, what, OneLine(PanelPipe.Text(o, "name")), on) : null;
            default:
                why = "unknown";
                return null;
        }
    }

    /// <summary>A name of a device or a plan: one short line, whatever came.</summary>
    private static string OneLine(string s)
    {
        var clean = new string(s.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        return clean.Length <= 60 ? clean : clean[..60];
    }

    public static (string Title, string State) Words(PanelOrder o)
    {
        string title = o.What switch
        {
            "output" => Lang.T("Saída de som", "Sound output"),
            "input" => Lang.T("Microfone", "Microphone"),
            "hdr" => "HDR",
            "night" => Lang.T("Luz noturna", "Night light"),
            "quiet" => Lang.T("Não perturbe", "Do not disturb"),
            "awake" => Lang.T("Manter acordado", "Keep awake"),
            "plan" => Lang.T("Plano de energia", "Power plan"),
            "theme" => Lang.T("Tema", "Theme"),
            "bluetooth" => "Bluetooth",
            "network" => Lang.T("Rede", "Network"),
            _ => o.Name.Length > 0 ? o.Name : Lang.T("Aparelho", "Device"),
        };
        if (o.What == "device") return (title, o.On switch { true => Lang.T("conectado", "connected"), false => Lang.T("desconectado", "disconnected"), _ => "" });
        return (title, o.Name.Length > 0 ? o.Name : o.On switch { true => Lang.T("ligado", "on"), false => Lang.T("desligado", "off"), _ => "" });
    }
}

internal static class PanelTests
{
    public static string Run()
    {
        var sb = new StringBuilder();
        void Ok(bool cond, string what) => sb.AppendLine((cond ? "ok      " : "FALHOU  ") + what);
        PanelOrder? Read(string json, out string why) => PanelProtocol.Understand((JsonObject)JsonNode.Parse(json)!, out why);

        Ok(Read("{\"do\":\"focus\",\"id\":\"work\",\"on\":true}", out _) is { Do: "focus", What: "work", On: true }, "a focus mode is asked by its id");
        Ok(Read("{\"do\":\"focus\",\"id\":\"work\"}", out var w1) == null && w1 == "bad", "a focus order without on or off is refused");
        Ok(Read("{\"do\":\"tell\",\"what\":\"plan\",\"name\":\"Alto\\n desempenho \\u202e\"}", out _) is { Name: "Alto desempenho" }, "a name becomes one clean line");
        Ok(Read("{\"do\":\"tell\",\"what\":\"volume\",\"on\":true}", out var w2) == null && w2 == "bad", "the volume is never told");
        Ok(Read("{\"do\":\"quit\"}", out var w3) == null && w3 == "unknown", "an order that is not on the list does nothing");
        string previous = Lang.Choice;
        try
        {
            Lang.Set("pt");
            Ok(PanelProtocol.Words(new("tell", "night", "", true)) == ("Luz noturna", "ligado") && PanelProtocol.Words(new("tell", "device", "Fone", false)) == ("Fone", "desconectado"), "what changed, in Portuguese");
            Lang.Set("en");
            Ok(PanelProtocol.Words(new("tell", "theme", "", null)) == ("Theme", "") && PanelProtocol.Words(new("tell", "output", "Speakers", null)) == ("Sound output", "Speakers"), "what changed, in English");
        }
        finally { Lang.Set(previous); }

        string png = Path.Combine(Path.GetTempPath(), "ilha-leme.png");
        File.Delete(png);
        using (var g = new Grafico())
        {
            var p = new Palco(g);
            var scenes = new[] { PanelModule.Scene(p, "Luz noturna", "ligado", true), PanelModule.Scene(p, "HDR", "desligado", false),
                PanelModule.Scene(p, "Saída de som", "Fones de exemplo com um nome muito comprido (Bluetooth)", true), PanelModule.Scene(p, "Um aparelho com um nome comprido demais", "conectado", true) };
            Offscreen.Scenes(png, p, scenes);
            foreach (var s in scenes) s.Soltar();
        }
        Ok(File.Exists(png), "the notice drawn in " + png);

        var focus = new List<(string, string, bool)> { ("work", "Trabalho", false), ("sleep", "Sono", false) };
        var asked = new List<string>();
        var gate = new object();
        string Obey(JsonObject o)
        {
            if (PanelProtocol.Understand(o, out string why) is not { } a) return why;
            asked.Add(a.Do + " " + a.What);
            if (a.Do != "focus") return "";
            if (!focus.Any(f => f.Item1 == a.What)) return "none";
            focus = focus.Select(f => (f.Item1, f.Item2, f.Item1 == a.What && a.On == true)).ToList();
            return "";
        }
        PanelPipe Serve(string at) => new(at, () => PanelProtocol.State(new(focus, true, false, true, true)), Obey,
            f => { lock (gate) return Task.FromResult(f()); });
        string name = "Ilha.Panel.Test." + Guid.NewGuid().ToString("N");
        using (var pipe = Serve(name))
        {
            string Ask(string line)
            {
                using var c = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                c.Connect(3000);
                c.Write(Encoding.UTF8.GetBytes(line + "\n"));
                return new StreamReader(c).ReadLine() ?? "";
            }
            var watch = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            watch.Connect(3000);
            watch.Write("{\"v\":1,\"do\":\"watch\"}\n"u8);
            var lines = new StreamReader(watch);
            Ok(lines.ReadLine()?.Contains("\"id\":\"work\"") == true && pipe.Watched, "pipe: the state arrives and the panel counts as open");
            Ok(Ask("{\"v\":1,\"do\":\"focus\",\"id\":\"sleep\",\"on\":true}").Contains("\"name\":\"Sono\",\"on\":true"), "pipe: the answer is the state after the order");
            pipe.Changed();
            var news = lines.ReadLineAsync();
            Ok(news.Wait(3000) && news.Result?.Contains("\"name\":\"Sono\",\"on\":true") == true, "pipe: who watches is told");
            Ok(Ask("{\"v\":1,\"do\":\"focus\",\"id\":\"gone\",\"on\":true}").Contains("\"why\":\"none\"") && Ask("junk").Contains("\"why\":\"bad\"") && Ask("{\"v\":9,\"do\":\"note\"}").Contains("\"why\":\"unknown\""), "pipe: what makes no sense is refused");
            string huge;
            try { huge = Ask(new string('x', 200_000)); } catch (IOException) { huge = ""; }
            Ok(huge == "" && !asked.Contains("note "), "pipe: a huge line ends the talk");
            watch.Dispose();
            for (int i = 0; i < 100 && pipe.Watched; i++) System.Threading.Thread.Sleep(20);
            Ok(!pipe.Watched, "pipe: the panel closed is noticed");
        }
        // for the test of the other side: ILHA_TEST_PANEL=<name>,<seconds>
        var hold = (Environment.GetEnvironmentVariable("ILHA_TEST_PANEL") ?? "").Split(',');
        if (hold.Length == 2 && int.TryParse(hold[1], out int seconds))
            using (var kept = Serve(hold[0]))
                for (int i = 0; i < Math.Clamp(seconds, 1, 120) * 5; i++) { System.Threading.Thread.Sleep(200); kept.Changed(); }
        return sb.ToString().TrimEnd();
    }
}
