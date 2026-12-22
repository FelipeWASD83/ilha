using System;
using System.Collections.Generic;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Ilha;

/// <summary>
/// The compact pill of a coding agent (Claude Code, Codex): its mark on the left (drawn by the activity), the step on the
/// right and the project before it. A new step slides in from below while the old one leaves.
/// </summary>
internal sealed class AgentPill
{
    /// <summary>What the pill says now. Color is the step's: white working, the activity's accent when it needs the person.</summary>
    public readonly record struct Line(string Status, string Project, Color4 Color);

    // fixed: the text changes with every tool, and another width would rebuild the scene (with its transition) each time
    public static readonly Vector2 Size = new(240, 24);
    private const float MARK = 34, STATUS_MAX = 160;

    private readonly Func<Line?> _now;
    private readonly List<(Palco P, Cena Scene, Superficie Surface)> _layers = new();
    private Line? _shown;

    public AgentPill(Func<Line?> now) => _now = now;

    /// <summary>Puts the text in a compact scene (the mark is the caller's).</summary>
    public void AddTo(Palco p, Cena scene)
    {
        var surface = p.Desenho(scene, Vector2.Zero, scene.Tamanho, (dc, size) =>
        {
            if (_now() is { } line) Draw(p, dc, size, line);
        });
        var layer = (p, scene, surface);
        _layers.Add(layer);
        scene.AoSoltar += () => _layers.Remove(layer);
        Settle();
    }

    /// <summary>What is on the pill now is what it should show: the next change animates from here.</summary>
    public void Settle() => _shown = _now();

    /// <summary>Call before redrawing: animates if the text changed.</summary>
    public void Animate()
    {
        var now = _now();
        var old = _shown;
        _shown = now;
        if (old is not { } o || now is not { } n || o.Status == n.Status && o.Project == n.Project) return;
        foreach (var (p, scene, surface) in _layers.ToArray())
            ContentSwap.Play(p, scene, surface, (dc, size) => Draw(p, dc, size, o), new Vector2(0, -1), 14, 300);
    }

    private static void Draw(Palco p, ID2D1DeviceContext dc, Vector2 size, Line line)
    {
        var status = p.Texto.Medir(line.Status, 13);
        float w = MathF.Min(status.X, STATUS_MAX);
        p.Texto.Desenhar(dc, line.Status, new Vector2(size.X - w, (size.Y - status.Y) / 2), 13, line.Color, largura: STATUS_MAX);
        float left = size.X - w - 8 - MARK;
        if (left <= 24) return;
        var project = p.Texto.Medir(line.Project, 13, FontWeight.Normal);
        float wp = MathF.Min(project.X, left);
        p.Texto.Desenhar(dc, line.Project, new Vector2(size.X - w - 8 - wp, (size.Y - project.Y) / 2), 13, Cor.Secundario, FontWeight.Normal, largura: left);
    }
}
