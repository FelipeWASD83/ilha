using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ilha.IA;

/// <summary>
/// The translator of the selected text: Google for short texts, AI for long ones (OpenAI or Claude, switching sides by
/// itself when one runs out of credit). The keys are in Credential Manager (Ilha/openai and Ilha/anthropic), pasted in
/// the settings window. The id is still "ia" because the AI chat lived here too, until 4.7.0: what people saved for the
/// translator is under it.
/// </summary>
[Modulo("ia", "Tradutor", English = "Translator")]
internal sealed class ModuloIA : Modulo
{
    private ConfigIA _cfg = new();
    private ClienteIA? _cliente;
    private Tradutor? _tradutor;
    private AtividadeTradutor? _trad;

    public override Type? TipoConfig => typeof(ConfigIA);

    protected override void Iniciar(JsonObject cfg)
    {
        _cfg = Ler<ConfigIA>(cfg);
        _cliente = new ClienteIA(nome => Credenciais.Ler(nome));
        _tradutor = new Tradutor(_cliente);
        AplicarConfig();
        _trad = new AtividadeTradutor(S, _tradutor);
        S.Ilha.Adicionar(_trad);
        S.Menu.Adicionar(new ItemDoMenu
        {
            // where recording was before it moved to the menu's corner
            Id = "tradutor", Nome = Lang.T("Tradutor", "Translator"), Ordem = 55, Abrir = () => _trad.AbrirParaDigitar(),
            Detalhe = () => "PT ↔ EN",
            Icone = (dc, palco, r) => DesenharIconeTradutor(dc, palco, r),
        });
        var aTrad = S.Atalhos.Registrar("tradutor", new Atalho { Mods = Nativo.MOD_CONTROL | Nativo.MOD_ALT, Tecla = 0x54 }, () => _trad.Atalho(TeclaDoAtalho("tradutor", 0x54))); // T
        if (aTrad == null) S.Avisar(Lang.T("O atalho do tradutor (Ctrl + Alt + T) está ocupado por outro programa. Troque em atalhosModulos → tradutor.",
            "The translator shortcut (Ctrl + Alt + T) is taken by another program. Change it in atalhosModulos → tradutor."));
        S.Ilha.EstadoMudou += AoMudarEstado;
    }

    /// <summary>Two speech bubbles: a dim one with an "A" behind, a white one with a stroked 文 in front (all lines, no font).</summary>
    private static void DesenharIconeTradutor(Vortice.Direct2D1.ID2D1DeviceContext dc, Palco p, System.Drawing.RectangleF r)
    {
        float u = r.Width / 24f;
        System.Numerics.Vector2 P(float x, float y) => new(r.X + x * u, r.Y + y * u);
        var f = p.G.Fabrica;
        var tinta = new Vortice.Mathematics.Color4(0, 0, 0, 0.85f);
        var atras = new Vortice.Mathematics.Color4(1, 1, 1, 0.6f);
        Icone.Retangulo(dc, r.X + 1 * u, r.Y + 2 * u, 13 * u, 11 * u, 3.5f * u, atras);
        Icone.Triangulo(dc, f, P(3, 12.5f), P(6.5f, 12.5f), P(2.5f, 16), atras);
        Icone.Linha(dc, P(4.5f, 11), P(7.5f, 4.5f), 1.4f * u, tinta, f);
        Icone.Linha(dc, P(7.5f, 4.5f), P(10.5f, 11), 1.4f * u, tinta, f);
        Icone.Linha(dc, P(5.6f, 8.9f), P(9.4f, 8.9f), 1.3f * u, tinta, f);
        // a gap in the ball's own gray between the two bubbles
        Icone.Retangulo(dc, r.X + 8 * u, r.Y + 8 * u, 16 * u, 13 * u, 4.5f * u, new Vortice.Mathematics.Color4(0.06f, 0.06f, 0.06f, 1f));
        Icone.Retangulo(dc, r.X + 9 * u, r.Y + 9 * u, 14 * u, 11 * u, 3.5f * u, Cor.Branco);
        Icone.Triangulo(dc, f, P(17.5f, 19.5f), P(21, 19.5f), P(21.5f, 23), Cor.Branco);
        Icone.Linha(dc, P(16, 10.6f), P(16, 12.2f), 1.3f * u, tinta, f);
        Icone.Linha(dc, P(12.4f, 13), P(19.6f, 13), 1.3f * u, tinta, f);
        Icone.Linha(dc, P(13.6f, 13.6f), P(18.8f, 18.8f), 1.3f * u, tinta, f);
        Icone.Linha(dc, P(18.4f, 13.6f), P(13.2f, 18.8f), 1.3f * u, tinta, f);
    }

    private int TeclaDoAtalho(string nome, int padrao) =>
        S.Config().AtalhosModulos.TryGetValue(nome, out var a) ? a.Tecla : padrao;

    private void AplicarConfig()
    {
        if (_tradutor == null) return;
        _tradutor.LimiteGoogle = Math.Max(0, _cfg.LimiteGoogle);
        _tradutor.LimiteIA = Math.Clamp(_cfg.LimiteTradutorIA, 500, 100_000);
        _tradutor.ModeloIA = string.IsNullOrWhiteSpace(_cfg.TradutorModelo) ? "gpt-6-luna" : _cfg.TradutorModelo.Trim();
        _tradutor.ReservaIA = _cfg.TradutorReserva;
    }

    public override void ConfigMudou(JsonObject cfg)
    {
        _cfg = Ler<ConfigIA>(cfg);
        AplicarConfig();
    }

    // a ilha recolheu: o que estava traduzindo para, ninguém vai ver (a troca de cartão sem mudar de estado
    // chega pelo ExpandidaMudou da atividade)
    private void AoMudarEstado(Estado e)
    {
        if (S.Ilha.Expandida != _trad) _trad?.Interromper(fecharCampo: true);
    }

    public override void Contexto(Contexto ctx)
    {
        if (ctx.Competitivo) _trad?.Interromper(fecharCampo: true);
    }

    public override void Parar()
    {
        S.Ilha.EstadoMudou -= AoMudarEstado;
        _trad?.Interromper(fecharCampo: true);
    }

    public override string Autoteste() => TestesIA.Rodar();
}

/// <summary>
/// The fields of the chat (modelo, modelos, esforco, reserva, trocasNoHistorico, maxSaida, ladoMaiorDaImagem) left in
/// 4.8.0. In a config.json from before they stay where they are, unread.
/// </summary>
public sealed class ConfigIA
{
    /// <summary>Modelo do tradutor (claude-* vai para a Anthropic, o resto para a OpenAI).</summary>
    [Label("Modelo do tradutor", "Translator model")]
    [JsonPropertyName("tradutorModelo")] public string TradutorModelo { get; set; } = "gpt-6-luna";
    /// <summary>"auto" (o par do outro lado), um id do outro lado ou "nenhuma".</summary>
    [Label("Reserva do tradutor", "Translator fallback")]
    [JsonPropertyName("tradutorReserva")] public string TradutorReserva { get; set; } = "auto";
    /// <summary>Até quantos caracteres vai pelo Google (de graça); acima, pela IA.</summary>
    [Label("Limite do Google (caracteres)", "Google limit (characters)")]
    [JsonPropertyName("limiteGoogle")] public int LimiteGoogle { get; set; } = 1200;
    /// <summary>Texto maior que isso é cortado antes de ir para a IA (freio de gasto).</summary>
    [Label("Limite do tradutor por IA (caracteres)", "AI translator limit (characters)")]
    [JsonPropertyName("limiteTradutorIA")] public int LimiteTradutorIA { get; set; } = 12000;
}

/// <summary>Nomes dos modelos para a tela.</summary>
internal static class Modelos
{
    private static readonly Dictionary<string, string> Conhecidos = new()
    {
        ["gpt-6-luna"] = "GPT-6 Luna", ["gpt-6.1-sol"] = "GPT-6.1 Sol", ["gpt-6-sol"] = "GPT-6 Sol", ["gpt-6-astra"] = "GPT-6 Astra",
        ["claude-haiku-5-5"] = "Claude Haiku 5.5", ["claude-sonnet-5-5"] = "Claude Sonnet 5.5", ["claude-opus-5-5"] = "Claude Opus 5.5",
    };

    public static string Rotulo(string id)
    {
        if (Conhecidos.TryGetValue(id, out var r)) return r;
        var m = Regex.Match(id, @"^claude-([a-z]+)-(\d+)(?:-(\d+))?$");
        if (m.Success)
            return "Claude " + char.ToUpper(m.Groups[1].Value[0]) + m.Groups[1].Value[1..] + " " + m.Groups[2].Value + (m.Groups[3].Success ? "." + m.Groups[3].Value : "");
        if (id.StartsWith("gpt-"))
        {
            var partes = id[4..].Split('-');
            return "GPT-" + partes[0] + string.Concat(partes.Skip(1).Select(p => " " + (p.Length > 0 ? char.ToUpper(p[0]) + p[1..] : p)));
        }
        return id;
    }

    public static string Dinheiro(double? custo)
    {
        if (custo == null) return "";
        if (custo < 0.0001) return Lang.T("< US$ 0,0001", "< $0.0001");
        return Lang.T("US$ ", "$") + custo.Value.ToString(custo < 0.01 ? "0.0000" : "0.000", Lang.Culture);
    }
}

/// <summary>Junta pedidos de redesenho num quadro a cada ~33 ms (o stream manda dezenas de pedaços por segundo).</summary>
internal sealed class Agendador : IDisposable
{
    private readonly System.Windows.Forms.Timer _t = new() { Interval = 33 };

    public Agendador(Action acao)
    {
        _t.Tick += (_, _) => { _t.Stop(); acao(); };
    }

    public void Pedir() { if (!_t.Enabled) _t.Start(); }

    public void Dispose() => _t.Dispose();
}
