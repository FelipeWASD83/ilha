using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using Ilha.Claude;
using Vortice.DirectWrite;

namespace Ilha.Codex;

/// <summary>
/// Codex on the island: the thread that needs the person or, with none, the one that began last. The pill tells the step
/// and the project; the card adds since when, and the other threads at work (a click on one shows it). What only exists
/// for Claude Code (model, effort, permission buttons, message) is not here: Codex has no local way in for them.
/// </summary>
internal sealed class CodexActivity : Atividade
{
    public override string Tipo => "codex";
    public override string Nome => "Codex";
    // it comes and goes with every message: what deserves the island open has an alert of its own
    public override bool AnunciaChegada => false;

    private readonly CodexThreads _threads;
    private readonly AgentPill _pill;
    private readonly List<CodexMark> _marks = new();
    private CodexMark.Mood _mood;
    private string? _chosen;
    private string _layout = "", _text = "";

    public CodexActivity(CodexThreads threads)
    {
        _threads = threads;
        _pill = new AgentPill(() => Now);
    }

    private CodexThread? Shown
    {
        get
        {
            var working = _threads.Working();
            if (working.Find(t => t.Id == _chosen) is { } chosen) return chosen;
            _chosen = null;
            return working.FirstOrDefault();
        }
    }

    private List<CodexThread> Others(CodexThread? shown) => _threads.Working().Where(t => t != shown).Take(3).ToList();

    /// <summary>What the pill says.</summary>
    internal AgentPill.Line? Now => Shown is { } t
        ? new AgentPill.Line(CodexText.Status(t), CodexText.Project(t.Project), t.NeedsPerson ? Cor.Laranja : Cor.Branco)
        : null;

    /// <summary>Called after every change in the threads: shows, hides or draws again only what is different.</summary>
    public void Refresh()
    {
        if (Shown is not { } t) { Desligar(); return; }
        _mood = t.NeedsPerson ? CodexMark.Mood.Waiting : t.Step == CodexStep.Thinking ? CodexMark.Mood.Thinking : CodexMark.Mood.Working;
        foreach (var m in _marks) m.Show(_mood);
        var others = Others(t);
        // the buttons of the card belong to the threads that are on it
        string layout = string.Join('|', others.Select(o => o.Id).Prepend(t.Id));
        string text = string.Join('|', others.Select(o => CodexText.Status(o) + o.Project).Prepend($"{CodexText.Status(t)}{t.Project}{CodexText.Since(t)}{_threads.Working().Count}"));
        bool moved = layout != _layout, said = text != _text;
        _layout = layout;
        _text = text;
        if (!Ativa) { Ligar(); return; }
        if (moved) { _pill.Settle(); MudouTamanho(); }
        else if (said) { _pill.Animate(); Redesenhar(); }
    }

    // ------------------------------------------------------------------ scenes

    private void AddMark(Palco p, Cena c, Vector2 pos, float side)
    {
        var mark = new CodexMark(p, c, pos, side);
        mark.Show(_mood);
        _marks.Add(mark);
        c.AoSoltar += () => _marks.Remove(mark);
    }

    protected override Cena Montar(Palco p, Forma f)
    {
        if (f is not (Forma.Bolha or Forma.Compacta)) return Card(p);
        var c = p.NovaCena(f == Forma.Bolha ? new Vector2(24, 24) : AgentPill.Size);
        AddMark(p, c, Vector2.Zero, 24);
        if (f == Forma.Compacta) _pill.AddTo(p, c);
        return c;
    }

    private const float WIDTH = 340, TOP = 28, STATUS = 46, GAP = 8, ROW = 22;

    private Cena Card(Palco p)
    {
        var others = Others(Shown);
        var c = p.NovaCena(new Vector2(WIDTH, TOP + STATUS + (others.Count > 0 ? GAP + others.Count * ROW : 0)));
        AddMark(p, c, new Vector2(-2, -4), 26);
        p.Desenho(c, Vector2.Zero, c.Tamanho, (dc, _) =>
        {
            if (Shown is not { } t) return;
            p.Texto.Desenhar(dc, t.Project.Length > 0 ? "Codex · " + t.Project : "Codex", new Vector2(32, 1), 13, Cor.Secundario, largura: WIDTH - 32 - 70);
            int n = _threads.Working().Count;
            if (n > 1)
            {
                string count = Lang.T($"{n} sessões", $"{n} sessions");
                p.Texto.Desenhar(dc, count, new Vector2(WIDTH - p.Texto.Medir(count, 12, FontWeight.Normal).X, 2), 12, Cor.Secundario, FontWeight.Normal);
            }
            p.Texto.Desenhar(dc, CodexText.Status(t), new Vector2(0, TOP - 2), 20, t.NeedsPerson ? Cor.Laranja : Cor.Branco, largura: WIDTH);
            p.Texto.Desenhar(dc, CodexText.Since(t), new Vector2(0, TOP + 25), 12, Cor.Secundario, FontWeight.Normal, largura: WIDTH);
            float y = TOP + STATUS + GAP;
            foreach (var o in Others(t))
            {
                string project = CodexText.Project(o.Project);
                Icone.Circulo(dc, new Vector2(4, y + 9), 3.5f, o.NeedsPerson ? Cor.Laranja : Cor.Secundario);
                p.Texto.Desenhar(dc, project, new Vector2(14, y), 13, Cor.Branco, largura: 130);
                float x = 14 + MathF.Min(130, p.Texto.Medir(project, 13).X) + 8;
                p.Texto.Desenhar(dc, CodexText.Status(o), new Vector2(x, y), 13, Cor.Secundario, FontWeight.Normal, largura: WIDTH - x);
                y += ROW;
            }
        });
        for (int i = 0; i < others.Count; i++)
        {
            string id = others[i].Id;
            c.Botoes.Add(new Botao { Area = new RectangleF(0, TOP + STATUS + GAP + i * ROW - 2, WIDTH, ROW), Acao = () => { _chosen = id; Refresh(); } });
        }
        return c;
    }
}

/// <summary>Everything the island says about a thread. The words of the conversation never get here: only which kind of step it is.</summary>
internal static class CodexText
{
    public static string Project(string project) => project.Length > 0 ? project : "Codex";

    public static string Status(CodexThread t) => t.Waiting switch
    {
        CodexAsks.Nothing => Step(t.Step),
        CodexAsks.Answer => Lang.T("Fez uma pergunta", "Asked a question"),
        _ => Lang.T("Pedindo permissão", "Asking permission"),
    };

    public static string Step(CodexStep step) => step switch
    {
        CodexStep.Command => Lang.T("Rodando um comando", "Running a command"),
        CodexStep.WaitingCommand => Lang.T("Esperando um comando", "Waiting for a command"),
        CodexStep.Editing => Lang.T("Editando arquivos", "Editing files"),
        CodexStep.Searching => Lang.T("Pesquisando na web", "Searching the web"),
        CodexStep.Seeing => Lang.T("Vendo uma imagem", "Looking at an image"),
        CodexStep.Drawing => Lang.T("Criando uma imagem", "Creating an image"),
        CodexStep.Pausing => Lang.T("Fazendo uma pausa", "Taking a pause"),
        CodexStep.Agents => Lang.T("Falando com um agente", "Talking to an agent"),
        CodexStep.WaitingAgent => Lang.T("Esperando um agente", "Waiting for an agent"),
        CodexStep.Computer => Lang.T("Usando o computador", "Using the computer"),
        CodexStep.Tool => Lang.T("Usando uma ferramenta", "Using a tool"),
        _ => Lang.T("Pensando", "Thinking"),
    };

    /// <summary>The line under the status, on the card.</summary>
    public static string Since(CodexThread t)
    {
        static string Clock(double at) => DateTimeOffset.FromUnixTimeMilliseconds((long)(at * 1000)).ToLocalTime().ToString("HH:mm", Lang.Culture);
        if (t.NeedsPerson) return Lang.T($"Responda no Codex · esperando desde {Clock(t.WaitingSince)}", $"Answer in Codex · waiting since {Clock(t.WaitingSince)}");
        return t.Since > 0 ? Lang.T("Trabalhando desde ", "Working since ") + Clock(t.Since) : Lang.T("Trabalhando", "Working");
    }

    /// <summary>The alert at the end of a turn.</summary>
    public static (string Title, string Sub) Ended(CodexNews.Ending e) =>
        (e.Failed ? Lang.T("Codex parou com erro", "Codex stopped with an error")
            : e.Asked ? Lang.T("Codex fez uma pergunta", "Codex asked a question")
            : Lang.T("Codex terminou", "Codex finished"),
        Project(e.Project) + (e.Seconds > 0 ? " · " + Neutro.Duracao(e.Seconds) : ""));

    /// <summary>The alert that asks for the person.</summary>
    public static (string Title, string Sub) Asks(CodexThread t) =>
        (t.Waiting is CodexAsks.Permission or CodexAsks.Approval ? Lang.T("Codex pede permissão", "Codex asks for permission") : Lang.T("Codex fez uma pergunta", "Codex asked a question"),
        t.Project.Length > 0 ? t.Project + Lang.T(" · responda no Codex", " · answer in Codex") : Lang.T("Responda no Codex", "Answer in Codex"));
}
