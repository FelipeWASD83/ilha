using System;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using Ilha.Peripherals;

namespace Ilha.Acervo;

/// <summary>
/// Acervo, his game library (his request on 10/12/2026: "a ilha tá tampando a barra de cima, a solução é fazer a ilha
/// literalmente se transformar na barra de cima do app"). Acervo keeps the pipe `Acervo.Bar` open while its window
/// runs (`acervo/docs/canal-da-ilha.md`). The island tells it where the compact pill sits; Acervo answers with its row
/// of recent games and whether its window is in front and under the island. Then the pill becomes that row, Acervo
/// hides its own and lines its other pills up with the island, and a click on a game opens it in Acervo.
/// </summary>
[Modulo("acervo", "Acervo (barra do app)", English = "Acervo (app bar)")]
internal sealed class AcervoModule : Modulo
{
    private const string Exe = "acervo.exe";

    private AcervoActivity? _activity;
    private GearHubLink? _link;
    private readonly AcervoBarState _state = new();
    private (int, int, int) _sentIsland;
    private bool? _sentShowing;
    private bool _front, _stopped;

    protected override void Iniciar(JsonObject cfg)
    {
        _activity = new AcervoActivity(id => _link?.Send(AcervoProtocol.Open(id)));
        S.Ilha.Adicionar(_activity);
        _link = new GearHubLink(AcervoProtocol.PipeName,
            line => S.NaInterface(() => OnLine(line)),
            on => S.NaInterface(() => OnConnection(on)),
            IsAcervo) { LogName = "acervo", ServerName = "Acervo" };
        _link.Start();
        _front = IsFront(S.ContextoAtual());
    }

    public override void Parar()
    {
        _stopped = true;
        _link?.Dispose();
        _link = null;
    }

    public override void Contexto(Contexto ctx)
    {
        if (_stopped) return;
        _front = IsFront(ctx);
        // Acervo came to the front: look for its pipe now instead of at the next 5 s retry
        if (_front && _link is { Connected: false }) _link.Poke();
        SendIsland(force: false);
        Apply();
    }

    private static bool IsFront(Contexto ctx) =>
        !ctx.Competitivo && ctx.Processo.Equals(Exe, StringComparison.OrdinalIgnoreCase);

    private static bool IsAcervo(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals("acervo", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    private void OnConnection(bool on)
    {
        if (_stopped) return;
        _sentShowing = null;
        if (on)
        {
            Log.Escrever("acervo: conectado");
            SendIsland(force: true);
        }
        else
        {
            Log.Escrever("acervo: desconectado");
            _state.Reset();
        }
        Apply();
    }

    private void OnLine(string line)
    {
        if (_stopped) return;
        if (_state.Feed(line)) Apply();
    }

    private void SendIsland(bool force)
    {
        if (_link is not { Connected: true }) return;
        var (x, top, h) = S.Ilha.PilulaCompactaNaTela;
        if (!force && _sentIsland == (x, top, h)) return;
        if (_link.Send(AcervoProtocol.Island(x, top, h))) _sentIsland = (x, top, h);
    }

    /// <summary>The bar shows when Acervo asks for it and its window really is the one in front.</summary>
    private void Apply()
    {
        bool on = _link is { Connected: true } && _front && _state.Show && _state.Games.Count > 0 && !S.Config().Pausada;
        _activity?.Set(on, _state.Games);
        if (_link is { Connected: true } && _sentShowing != on && _link.Send(AcervoProtocol.Showing(on))) _sentShowing = on;
    }

    // ------------------------------------------------------------------ self test

    public override string Autoteste()
    {
        var r = new StringBuilder();
        void Check(bool ok, string what) => r.AppendLine((ok ? "ok      " : "FALHOU  ") + what);

        var st = new AcervoBarState();
        Check(!st.Feed("{\"type\":\"hello\",\"app\":\"acervo\"}") && !st.Show, "hello não muda a barra");
        Check(!st.Feed("{quebrada") && !st.Show, "linha quebrada é ignorada");
        string bar = "{\"type\":\"bar\",\"show\":true,\"extra\":1,\"games\":[" +
                     "{\"id\":\"steam_1\",\"name\":\"Jogo Um\",\"image\":\"C:\\\\x\\\\a.png\",\"color\":\"#ff8000\",\"current\":true}," +
                     "{\"id\":\"epic_2\",\"name\":\"Outro: Jogo\",\"color\":\"nada\",\"playing\":true}," +
                     "{\"name\":\"sem id\"}]}";
        Check(st.Feed(bar), "bar muda o estado");
        Check(st.Show && st.Games.Count == 2, "jogo sem id fica de fora");
        Check(st.Games[0].Image == "C:\\x\\a.png" && st.Games[0].Current && !st.Games[0].Playing, "campos do primeiro jogo");
        Check(MathF.Abs(st.Games[0].Color.R - 1f) < 0.01f && MathF.Abs(st.Games[0].Color.G - 128 / 255f) < 0.01f && st.Games[0].Color.B < 0.01f, "cor #ff8000");
        Check(st.Games[1].Playing && st.Games[1].Image == "" && st.Games[1].Color.R > 0.3f, "cor inválida vira cinza");
        Check(!st.Feed(bar), "a mesma barra de novo não conta como mudança");
        Check(st.Feed(bar.Replace("\"show\":true", "\"show\":false")) && !st.Show, "show false");
        var many = new StringBuilder("{\"type\":\"bar\",\"show\":true,\"games\":[");
        for (int i = 0; i < 15; i++) many.Append(i > 0 ? "," : "").Append($"{{\"id\":\"g{i}\",\"name\":\"G{i}\"}}");
        st.Feed(many.Append("]}").ToString());
        Check(st.Games.Count == AcervoProtocol.MaxGames, $"no máximo {AcervoProtocol.MaxGames} jogos");
        st.Reset();
        Check(!st.Show && st.Games.Count == 0, "reset limpa");
        Check(AcervoBarState.Initials("Counter-Strike 2") == "CS" && AcervoBarState.Initials("skate.") == "S" && AcervoBarState.Initials("") == "?", "iniciais");
        Check(AcervoActivity.Width(0) == 0 && MathF.Abs(AcervoActivity.Width(3) - (3 * 24 + 2 * 10 + 6)) < 0.01f, "largura da barra");
        Check(JsonNode.Parse(AcervoProtocol.Island(100, 8, 45))!["cmd"]!.GetValue<string>() == "island", "pedido island");
        Check(JsonNode.Parse(AcervoProtocol.Open("steam_1"))!["id"]!.GetValue<string>() == "steam_1", "pedido open");

        LinkTest(r, Check);
        return r.ToString();
    }

    /// <summary>A fake Acervo on a pipe of its own: hello and bar come in, island and open go out, a drop reconnects.</summary>
    private static void LinkTest(StringBuilder r, Action<bool, string> check)
    {
        string name = "Acervo.Bar.Teste." + Environment.ProcessId;
        var lines = new System.Collections.Concurrent.BlockingCollection<string>();
        var conns = new System.Collections.Concurrent.BlockingCollection<bool>();
        using var link = new GearHubLink(name, lines.Add, conns.Add, pid => pid == Environment.ProcessId) { RetryMs = 300, LogName = "acervo", ServerName = "Acervo" };
        try
        {
            for (int round = 0; round < 2; round++)
            {
                using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                if (round == 0) link.Start(); else link.Poke();
                var wait = server.WaitForConnectionAsync();
                check(wait.Wait(3000), $"rodada {round + 1}: conectou");
                check(conns.TryTake(out bool on, 2000) && on, $"rodada {round + 1}: aviso de conexão");
                var w = new System.IO.StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                var rd = new System.IO.StreamReader(server, new UTF8Encoding(false));
                w.WriteLine("{\"type\":\"hello\",\"app\":\"acervo\"}");
                w.WriteLine("{\"type\":\"bar\",\"show\":true,\"games\":[]}");
                check(lines.TryTake(out var l1, 2000) && l1.Contains("hello") && lines.TryTake(out var l2, 2000) && l2.Contains("bar"), $"rodada {round + 1}: linhas chegam em ordem");
                // the pipe has no buffer: a write waits for the other end to read, so the read goes first (the real
                // Acervo always has one pending)
                var got = rd.ReadLineAsync();
                check(link.Send(AcervoProtocol.Open("x")), $"rodada {round + 1}: pedido sai");
                check(got.Wait(2000) && got.Result != null && got.Result.Contains("\"open\""), $"rodada {round + 1}: o Acervo recebe o pedido");
                server.Disconnect();
                check(conns.TryTake(out bool off, 3000) && !off, $"rodada {round + 1}: queda avisada");
            }
        }
        catch (Exception e) { check(false, "canal: " + e.Message); }
    }
}
