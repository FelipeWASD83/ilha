using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Vortice.DirectWrite;
using Vortice.Mathematics;

namespace Ilha;

/// <summary>
/// 4.8.0: tells, once in a lifetime, where the AI chat went. Only on a PC that had the chat (see
/// <see cref="Config.RetireChat"/>) and that does not have Orla yet. It waits for a moment when the island can open a
/// card, and it only counts as seen when the card was drawn.
/// </summary>
internal sealed class OrlaNotice : IDisposable
{
    public const string Page = "https://github.com/FelipeWASD83/desktop-glow/releases/latest";
    private const float W = 452, H = 74;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 20_000 };
    private readonly Ilha _island;
    private readonly Func<Config> _config;
    private readonly Func<bool> _busy;
    private Alerta? _alert;

    /// <summary>`busy`: something fills the screen, and the notice is no reason to go over it.</summary>
    public OrlaNotice(Ilha island, Func<Config> config, Func<bool> busy)
    {
        (_island, _config, _busy) = (island, config, busy);
        _timer.Tick += (_, _) => Try();
        if (config().ShowOrlaNotice == true) _timer.Start();
    }

    private void Try()
    {
        if (_config().ShowOrlaNotice != true) { _timer.Stop(); return; }
        if (IsHere(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Orla")))
        {
            Settle("a Orla já está neste PC");
            return;
        }
        // Do Not Disturb does not hold it: it comes once, without a sound, and somebody's chat just disappeared
        _alert ??= new Alerta { Tipo = "orla", Som = "", Importante = true, Segundos = 12, Criar = Card };
        if (!_busy() && _island.PodeMostrarAlerta(_alert)) _island.Alertar(_alert);
    }

    private void Settle(string why)
    {
        _timer.Stop();
        _config().ShowOrlaNotice = false;
        _config().Salvar();
        Log.Escrever("aviso da Orla resolvido: " + why);
    }

    /// <summary>Orla installed in `folder` (`Orla.exe` there or one level down, by version) or running from anywhere.</summary>
    internal static bool IsHere(string folder, bool lookAtProcesses = true)
    {
        try
        {
            if (Directory.Exists(folder) && (File.Exists(Path.Combine(folder, "Orla.exe")) || Directory.EnumerateDirectories(folder).Any(d => File.Exists(Path.Combine(d, "Orla.exe")))))
                return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!lookAtProcesses) return false;
        var running = Process.GetProcessesByName("Orla");
        foreach (var p in running) p.Dispose();
        return running.Length > 0;
    }

    private Cena Card(Palco p)
    {
        // asked for again when the scale changes: it was seen all the same
        if (_config().ShowOrlaNotice == true) Settle("mostrado");
        var c = p.NovaCena(new Vector2(W, H));
        p.Desenho(c, Vector2.Zero, c.Tamanho, (dc, t) =>
        {
            Mark(dc, p, new Vector2(34, H / 2));
            p.Texto.Desenhar(dc, Lang.T("O chat de IA virou a Orla", "The AI chat became Orla"), new Vector2(68, 9), 15, Cor.Branco, FontWeight.Bold, largura: W - 84);
            p.Texto.Desenhar(dc, Lang.T("Agora é um app próprio, no mesmo Ctrl + Alt + J.", "Now an app of its own, on the same Ctrl + Alt + J."), new Vector2(68, 30), 12.5f, new Color4(1, 1, 1, 0.72f), FontWeight.Medium, largura: W - 84);
            p.Texto.Desenhar(dc, Lang.T("Clique para baixar no Desktop Glow.", "Click to download it in Desktop Glow."), new Vector2(68, 47), 12.5f, new Color4(0.47f, 0.76f, 1, 1), FontWeight.Medium, largura: W - 84);
        });
        c.Botoes.Add(new Botao { Area = new System.Drawing.RectangleF(0, 0, W, H), Acao = Open });
        return c;
    }

    /// <summary>Three waves of light, the way Orla draws a voice.</summary>
    private static void Mark(Vortice.Direct2D1.ID2D1DeviceContext dc, Palco p, Vector2 center)
    {
        (Color4 Color, float Phase, float Height)[] waves =
        {
            (new Color4(1, 0.55f, 0.38f, 1), 0.2f, 9), (new Color4(0.38f, 0.9f, 0.68f, 1), 2.3f, 7), (new Color4(0.45f, 0.62f, 1, 1), 4.1f, 8),
        };
        const int steps = 28;
        const float half = 20;
        foreach (var (color, phase, height) in waves)
        {
            Vector2 At(int i)
            {
                float u = i / (float)steps * 2 - 1, calm = (1 - u * u) * (1 - u * u);
                return center + new Vector2(u * half, MathF.Sin(u * 4.2f + phase) * height * calm);
            }
            for (int i = 0; i < steps; i++) Icone.Linha(dc, At(i), At(i + 1), 1.8f, color, p.G.Fabrica);
        }
    }

    private void Open()
    {
        try { Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Escrever("não abriu a página do Desktop Glow: " + e.Message); }
        if (_alert != null) _island.FecharAlerta(_alert);
    }

    public void Dispose() => _timer.Dispose();
}
