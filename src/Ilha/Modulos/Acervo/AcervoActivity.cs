using System;
using System.Collections.Generic;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Ilha.Acervo;

/// <summary>
/// Acervo's top bar, on the pill: the row of recent games Acervo would draw under the island. Each game is a button
/// (the compact scene takes the click, `BotoesNaCompacta`); the one on Acervo's screen gets a ring in its art color and
/// the one running a green dot, like in Acervo. There is no card: the bar is all there is.
/// </summary>
internal sealed class AcervoActivity : Atividade
{
    public const float Icon = 24, Gap = 10, Ring = 3;

    private readonly Action<string> _open;
    private IReadOnlyList<BarGame> _games = Array.Empty<BarGame>();

    public AcervoActivity(Action<string> open) => _open = open;

    public override string Tipo => "acervo";
    public override string Nome => "Acervo";
    // it is the app's own bar while the app is in front: nothing goes ahead of it
    public override bool NaFrente => true;
    public override bool TemExpandida => false;
    public override bool AnunciaChegada => false;
    public override bool BotoesNaCompacta => true;

    /// <summary>Shows the bar (or takes it away). Same games, other details: redraw; other count: new layout.</summary>
    public void Set(bool on, IReadOnlyList<BarGame> games)
    {
        bool sameCount = games.Count == _games.Count;
        _games = games;
        if (!on || games.Count == 0) { Desligar(); return; }
        if (!Ativa) { Ligar(); return; }
        if (sameCount) Redesenhar(); else MudouTamanho();
    }

    public static float Width(int count) => count <= 0 ? 0 : count * Icon + (count - 1) * Gap + Ring * 2;

    protected override Cena Montar(Palco p, Forma f)
    {
        var games = _games;
        if (f == Forma.Bolha)
        {
            // only if something ever puts it in a bubble: the current game alone
            var c = p.NovaCena(new Vector2(Icon, Icon));
            p.Desenho(c, Vector2.Zero, c.Tamanho, (dc, _) => { if (games.Count > 0) DrawGame(dc, p, Current(games), 0, 0, false); });
            return c;
        }
        var scene = p.NovaCena(new Vector2(Width(games.Count), Icon + Ring * 2));
        p.Desenho(scene, Vector2.Zero, scene.Tamanho, (dc, _) =>
        {
            // the redraw may come with a newer list of the same size
            var now = _games;
            for (int i = 0; i < now.Count; i++) DrawGame(dc, p, now[i], Ring + i * (Icon + Gap), Ring, true);
        });
        for (int i = 0; i < games.Count; i++)
        {
            int k = i;
            float x = Ring + i * (Icon + Gap) - Gap / 2;
            scene.Botoes.Add(new Botao
            {
                Area = new System.Drawing.RectangleF(x, -6, Icon + Gap, Icon + Ring * 2 + 12),
                Acao = () => { var now = _games; if (k < now.Count) _open(now[k].Id); },
            });
        }
        return scene;
    }

    private static BarGame Current(IReadOnlyList<BarGame> games)
    {
        foreach (var g in games) if (g.Current) return g;
        return games[0];
    }

    private static void DrawGame(ID2D1DeviceContext dc, Palco p, BarGame g, float x, float y, bool marks)
    {
        var center = new Vector2(x + Icon / 2, y + Icon / 2);
        if (g.Image.Length > 0 && System.IO.File.Exists(g.Image))
            Imagem.Desenhar(dc, p, g.Image, x, y, Icon);
        else
        {
            using var fill = dc.CreateSolidColorBrush(Darker(g.Color));
            dc.FillEllipse(new Ellipse(center, Icon / 2, Icon / 2), fill);
            string ini = AcervoBarState.Initials(g.Name);
            var size = p.Texto.Medir(ini, 9, FontWeight.SemiBold);
            p.Texto.Desenhar(dc, ini, new Vector2(center.X - size.X / 2, center.Y - size.Y / 2), 9, Cor.Branco, FontWeight.SemiBold);
        }
        using (var edge = dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 0.16f)))
            dc.DrawEllipse(new Ellipse(center, Icon / 2 - 0.25f, Icon / 2 - 0.25f), edge, 0.5f);
        if (!marks) return;
        if (g.Current)
        {
            using var ring = dc.CreateSolidColorBrush(g.Color);
            dc.DrawEllipse(new Ellipse(center, Icon / 2 + 2.2f, Icon / 2 + 2.2f), ring, 1.6f);
        }
        if (g.Playing)
        {
            var dot = new Vector2(x + Icon - 3, y + Icon - 3);
            using var black = dc.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 1f));
            using var green = dc.CreateSolidColorBrush(Cor.Verde);
            dc.FillEllipse(new Ellipse(dot, 4.5f, 4.5f), black);
            dc.FillEllipse(new Ellipse(dot, 3f, 3f), green);
        }
    }

    private static Color4 Darker(Color4 c) => new(c.R * 0.45f, c.G * 0.45f, c.B * 0.45f, 1f);
}
