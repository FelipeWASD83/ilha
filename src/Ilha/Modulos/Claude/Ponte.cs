using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using Condition = System.Windows.Automation.Condition;

namespace Ilha.Claude;

/// <summary>
/// O que a ponte leu de um painel de sessão do app. <see cref="Nivel"/> is the base effort level (0..4, Low to Max)
/// and <see cref="Ultracode"/> is the separate toggle; <see cref="Esforco"/> is the app's text ("Alto · Ultracode").
/// </summary>
internal sealed record PainelLido(string? Nome, string? Modelo, string? Esforco, int? Nivel, bool Ultracode, string? Permissao, bool Foco);

internal sealed record RespostaPonte
{
    public bool Ok { get; init; }
    public string? Erro { get; init; }
    public List<PainelLido> Paineis { get; init; } = new();
    public PainelLido? Painel { get; init; }
    /// <summary>Os modelos que o menu do app mostrou (o "modelo" sempre lê, para a lista da ilha ficar certa).</summary>
    public List<string> Opcoes { get; init; } = new();

    public static RespostaPonte Falhou(string erro) => new() { Ok = false, Erro = erro };
}

/// <summary>
/// The app's permission modes. Until December 2026 each session had a button named after the mode ("Automático",
/// "Ignorar permissões"...), whose menu items start with the same name plus a description. In the app of 22/12/2026 the
/// list moved into the "+" menu of the message field; what stays on screen is a line of text ("Modo de permissão:
/// Ignorar permissões", none in the automatic mode) and a quick button back to the resting mode ("Alternar para
/// Automático"). Both ways are read.
/// </summary>
internal static class ModosDePermissao
{
    /// <summary>The modes the island's card offers.</summary>
    public static readonly string[] Nomes = { "Automático", "Manual", "Aceitar edições", "Plano", "Ignorar permissões" };

    // every name the app gave each mode, in Portuguese and English; the first one is the island's
    private static readonly string[][] Aliases =
    {
        new[] { "Automático", "Auto" },
        new[] { "Manual" },
        new[] { "Aceitar edições", "Accept edits" },
        new[] { "Plano", "Planejamento", "Plan" },
        new[] { "Ignorar permissões", "Bypass permissions" },
        new[] { "Não perguntar", "Don\u2019t ask", "Don't ask" },
    };
    private static readonly string[] Titles = { "Modo de permissão", "Permission mode" };
    private static readonly string[] QuickPrefixes = { "Alternar para ", "Switch to " };

    /// <summary>The label in the island, in the interface language.</summary>
    public static string Rotulo(string nome) => nome switch
    {
        "Automático" => Lang.T("Automático", "Auto"),
        "Aceitar edições" => Lang.T("Aceitar edições", "Accept edits"),
        "Plano" => Lang.T("Plano", "Plan"),
        "Ignorar permissões" => Lang.T("Ignorar permissões", "Bypass permissions"),
        "Não perguntar" => Lang.T("Não perguntar", "Don't ask"),
        _ => nome,
    };

    /// <summary>The button that opens the list of modes, by its name ("Modo rápido" is something else).</summary>
    public static bool EhBotao(string n) =>
        Nomes.Contains(n) || n.StartsWith("Ignorar permiss", StringComparison.Ordinal)
        || n.StartsWith("Modo", StringComparison.Ordinal) && !n.StartsWith("Modo rápido", StringComparison.Ordinal)
        || n.StartsWith("Permission mode", StringComparison.Ordinal) || n is "Accept edits" or "Bypass permissions";

    /// <summary>The mode a button, a line of text or a menu item stands for (null when it is not a known one).</summary>
    public static string? DoBotao(string? n)
    {
        if (n == null) return null;
        string t = WithoutTitle(n);
        return Aliases.FirstOrDefault(names => names.Any(a => t.StartsWith(a, StringComparison.OrdinalIgnoreCase)))?[0];
    }

    /// <summary>"Modo de permissão: Planejamento" gives "Planejamento"; anything else comes back as it is.</summary>
    public static string WithoutTitle(string n)
    {
        foreach (var t in Titles) if (n.StartsWith(t + ": ", StringComparison.Ordinal)) return n[(t.Length + 2)..].Trim();
        return n;
    }

    /// <summary>The mode of the quick button ("Alternar para Automático"); null for any other button. It is where the click goes, not the current mode.</summary>
    public static string? OfQuickButton(string n)
    {
        foreach (var t in QuickPrefixes) if (n.StartsWith(t, StringComparison.Ordinal)) return DoBotao(n[t.Length..]);
        return null;
    }

    /// <summary>The "+" menu's entry that opens the list of modes (its name may end with the current one).</summary>
    public static bool IsPlusMenuItem(string n) => Titles.Any(t => n.StartsWith(t, StringComparison.Ordinal));

    /// <summary>Every line of text that tells the current mode, for a search by exact name.</summary>
    public static IEnumerable<string> ModeLines => Titles.SelectMany(t => Aliases.SelectMany(a => a).Select(a => t + ": " + a));
}

/// <summary>
/// O botão do modelo do app: "Modelo: Opus 5.5 Alto · Ultracode" (lido em 01/11/2026), and since December 2026 with a
/// badge glued after the effort ("Modelo: Opus 5.6 Máx · Ultracode Uso de 5× ou mais"). The effort is a base level
/// (0..4: Baixo, Médio, Alto, Extra, Máx; Low, Medium, High, Extra high, Max in English) plus Ultracode, a separate
/// on/off toggle in the same submenu.
/// </summary>
internal static class BotaoDoModelo
{
    public static readonly string[] Niveis = { "Baixo", "Médio", "Alto", "Extra", "Máx" };
    public const string ULTRACODE = "Ultracode";
    private static readonly string[] RotulosPt = { "Baixo", "Médio", "Alto", "Extra", "Máx" };
    private static readonly string[] LabelsEn = { "Low", "Medium", "High", "Extra", "Max" };
    /// <summary>Effort labels shown in the island, in the interface language (parsing the app's button uses <see cref="IndiceDoNivel"/>).</summary>
    public static string[] Rotulos => Lang.English ? LabelsEn : RotulosPt;

    // every name the app may give each level, accent-free and lowercase (Portuguese and English)
    private static readonly string[][] Apelidos =
    {
        new[] { "baixo", "low" },
        new[] { "medio", "medium" },
        new[] { "alto", "high" },
        new[] { "extra", "extra alto", "extra high", "xhigh", "x-high", "x high" },
        new[] { "max", "maximo", "maximum" },
    };

    public static bool EhBotao(string nome) =>
        nome.StartsWith("Modelo: ", StringComparison.Ordinal) || nome.StartsWith("Model: ", StringComparison.Ordinal);

    /// <summary>The model menu is named after the button; matched by prefix because the name changes when Ultracode flips.</summary>
    public static bool EhMenuDoModelo(string nome) =>
        nome.StartsWith("Modelo:", StringComparison.Ordinal) || nome.StartsWith("Model:", StringComparison.Ordinal);

    public static bool EhEsforco(string nome) =>
        SemAcento(nome).StartsWith("esforco", StringComparison.Ordinal) || SemAcento(nome).StartsWith("effort", StringComparison.Ordinal);

    /// <summary>The Ultracode toggle: "Ultracode", maybe followed by a badge ("Ultracode Beta").</summary>
    public static bool EhUltracode(string nome)
    {
        string n = SemAcento(nome.Trim());
        return n == "ultracode" || n.StartsWith("ultracode ", StringComparison.Ordinal);
    }

    /// <summary>The effort text as the app writes it: base name plus " · Ultracode" when the toggle is on.</summary>
    public static string? Juntar(string? baseNome, bool ultra) =>
        baseNome is { Length: > 0 } b ? (ultra ? b + " · " + ULTRACODE : b) : ultra ? ULTRACODE : null;

    /// <summary>The base part of an effort text ("Alto · Ultracode" gives "Alto"; "Ultracode" alone gives null).</summary>
    public static string? BaseDe(string? esforco)
    {
        if (esforco == null) return null;
        string b = esforco.Split('·')[0].Trim();
        return b.Length == 0 || EhUltracode(b) ? null : b;
    }

    /// <summary>The effort shown in the island, in the interface language ("Alto · Ultracode", "High · Ultracode").</summary>
    public static string? Rotulo(int? nivel, bool ultra, string? esforcoDoApp = null)
    {
        string? b = nivel is int k && k >= 0 && k < Rotulos.Length ? Rotulos[k] : BaseDe(esforcoDoApp);
        return Juntar(b, ultra);
    }

    public static string SemAcento(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().ToLowerInvariant();
    }

    public static int IndiceDoNivel(string nome)
    {
        string n = Regex.Replace(SemAcento(nome.Trim()), @"\s+", " ");
        for (int k = 0; k < Apelidos.Length; k++) if (Array.IndexOf(Apelidos[k], n) >= 0) return k;
        return -1;
    }

    private static string[] Words(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The effort level written at word `i`, two-word names first ("Extra high", so "high" alone is not read as High).</summary>
    private static (string Name, int Level)? LevelAt(string[] words, int i)
    {
        for (int n = Math.Min(2, words.Length - i); n >= 1; n--)
        {
            string t = string.Join(' ', words[i..(i + n)]);
            int k = IndiceDoNivel(t);
            if (k >= 0) return (t, k);
        }
        return null;
    }

    /// <summary>
    /// (modelo, esforço como o app mostra, nível base 0 a 4, ultracode). The first level name after the model wins and
    /// what follows it is a badge, whatever it says; the level may also come in a part of its own ("Opus 5.6 · Máx").
    /// </summary>
    public static (string Modelo, string? Esforco, int? Nivel, bool Ultracode) Ler(string nome)
    {
        int dois = nome.IndexOf(':');
        string texto = dois >= 0 ? nome[(dois + 1)..].Trim() : nome.Trim();
        var partes = texto.Split('·').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (partes.Count == 0) return ("", null, null, false);
        bool ultra = partes.Skip(1).Any(EhUltracode);
        var palavras = Words(partes[0]);
        for (int i = 1; i < palavras.Length; i++)
            if (LevelAt(palavras, i) is var (achado, nivel)) return (string.Join(' ', palavras[..i]), Juntar(achado, ultra), nivel, ultra);
        string modelo = partes[0];
        // no level at all but a usage badge ("Haiku 5.5 Uso de 2× ou mais"): the model ends at its version number
        int versao = Array.FindIndex(palavras, p => p.Any(char.IsDigit));
        if (versao >= 0 && palavras.Skip(versao + 1).Any(p => char.IsDigit(p[0]) && p[^1] is '×' or 'x')) modelo = string.Join(' ', palavras[..(versao + 1)]);
        foreach (var parte in partes.Skip(1))
            if (LevelAt(Words(parte), 0) is var (achado, nivel)) return (modelo, Juntar(achado, ultra), nivel, ultra);
        return (modelo, Juntar(null, ultra), null, ultra);
    }

    /// <summary>The effort's own button, in the layouts that keep it apart from the model ("Esforço: Alto, Ultracode").</summary>
    public static bool IsEffortButton(string name) =>
        name.StartsWith("Esforço: ", StringComparison.Ordinal) || name.StartsWith("Effort: ", StringComparison.Ordinal);

    public static (string? Esforco, int? Nivel, bool Ultracode) ReadEffort(string name)
    {
        var parts = name[(name.IndexOf(':') + 1)..].Split('·', ',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        bool ultra = parts.Any(EhUltracode);
        foreach (var part in parts)
            if (LevelAt(Words(part), 0) is var (found, level)) return (Juntar(found, ultra), level, ultra);
        return (Juntar(null, ultra), null, ultra);
    }

    /// <summary>
    /// Which item of the effort list is that level: by name ("Médio Recomendado", "Máx 3.5x ou mais de uso"), since a
    /// model may offer fewer levels; by position when no name is known and the count is the usual one. -1 = not there.
    /// </summary>
    public static int LevelItem(IReadOnlyList<string> items, int level)
    {
        var levels = items.Select(i => LevelAt(Words(i), 0)?.Level ?? -1).ToList();
        int k = levels.IndexOf(level);
        if (k >= 0) return k;
        return items.Count == Niveis.Length && levels.All(n => n < 0) ? level : -1;
    }

    private static readonly Regex ModelInItem = new(@"^\p{L}[\p{L} ]*?\s\d+(\.\d+)*(\s\(?\d+[MK]\)?)?(?=\s|$)", RegexOptions.CultureInvariant);

    /// <summary>The model's name in an item of the model menu, without a description glued after it.</summary>
    public static string ModelName(string item) => ModelInItem.Match(item) is { Success: true } m ? m.Value : item;
}

/// <summary>
/// Ponte com o app desktop do Claude (aba Code) pela acessibilidade do Windows (UI Automation): lê o modelo e o
/// esforço de cada painel de sessão, troca os dois e manda mensagem, sem tecla e sem tirar o foco de onde ele está.
/// Roda numa thread MTA própria (a Microsoft manda chamar UIA fora da thread da interface), criada sob demanda e
/// encerrada depois de 30 s sem pedido; cada pedido tem prazo, e uma thread que travou é abandonada.
/// Os submenus do app só abrem por hover: um WM_MOUSEMOVE postado na janela dele abre sem mexer no cursor de verdade.
/// </summary>
internal sealed class PonteClaudeApp : IDisposable
{
    private sealed class Trabalho
    {
        public required Func<AutomationElement, RespostaPonte> Fazer;
        public required Action<RespostaPonte> Pronto;
        /// <summary>The session an action is for; null when it only reads.</summary>
        public string? Target;
        public int Feito;
    }

    private BlockingCollection<Trabalho>? _fila;
    private readonly object _trava = new();
    private bool _fechada;

    // ------------------------------------------------------------------ pedidos (qualquer thread; a resposta chega numa thread do pool)

    public void Estado(Action<RespostaPonte> pronto) => Pedir(Ler, pronto, 12000);

    public void TrocarModelo(string alvo, string modelo, Action<RespostaPonte> pronto) => Pedir(r => Modelo(r, alvo, modelo), pronto, 20000, alvo);

    /// <summary>Sets the base effort level (0..4); never touches the Ultracode toggle.</summary>
    public void TrocarEsforco(string alvo, int nivel, Action<RespostaPonte> pronto) => Pedir(r => Esforco(r, alvo, nivel), pronto, 16000, alvo);

    /// <summary>Turns the Ultracode toggle on or off (reads it first and only flips it when it differs).</summary>
    public void DefinirUltracode(string alvo, bool ligar, Action<RespostaPonte> pronto) => Pedir(r => Ultracode(r, alvo, ligar), pronto, 18000, alvo);

    public void Enviar(string alvo, string texto, Action<RespostaPonte> pronto) => Pedir(r => Mandar(r, alvo, texto), pronto, 15000, alvo);

    /// <summary>The permission mode menu of a session: with `modo` null only lists the options (Opcoes), else picks that one.</summary>
    public void Permissao(string alvo, string? modo, Action<RespostaPonte> pronto) => Pedir(r => ModoDePermissao(r, alvo, modo), pronto, 16000, alvo);

    private void Pedir(Func<AutomationElement, RespostaPonte> fazer, Action<RespostaPonte> pronto, int prazoMs, string? alvo = null)
    {
        Timer? prazo = null;
        var t = new Trabalho { Fazer = fazer, Target = alvo, Pronto = r => { prazo?.Dispose(); pronto(r); } };
        BlockingCollection<Trabalho> fila;
        lock (_trava)
        {
            if (_fechada) { pronto(RespostaPonte.Falhou(Lang.T("A ilha está fechando.", "The island is closing."))); return; }
            fila = _fila ??= NovaThread();
            try { fila.Add(t); }
            catch (InvalidOperationException) { fila = _fila = NovaThread(); fila.Add(t); }
        }
        prazo = new Timer(_ =>
        {
            if (Interlocked.Exchange(ref t.Feito, 1) != 0) return;
            // travou dentro da UIA: o próximo pedido sobe outra thread
            lock (_trava) { if (_fila == fila) { fila.CompleteAdding(); _fila = null; } }
            pronto(RespostaPonte.Falhou(Lang.T("O app do Claude demorou demais para responder.", "The Claude app took too long to respond.")));
        }, null, prazoMs, Timeout.Infinite);
    }

    private BlockingCollection<Trabalho> NovaThread()
    {
        var fila = new BlockingCollection<Trabalho>();
        var th = new Thread(() => Laco(fila)) { IsBackground = true, Name = "ilha: ponte com o app do Claude" };
        th.SetApartmentState(ApartmentState.MTA);
        th.Start();
        return fila;
    }

    private void Laco(BlockingCollection<Trabalho> fila)
    {
        // coordenadas em pixel de verdade: o WM_MOUSEMOVE e a UIA precisam falar a mesma língua
        try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }
        while (true)
        {
            Trabalho? t;
            try
            {
                if (!fila.TryTake(out t, 30000))
                {
                    // 30 s sem pedido: a thread sai (um pedido que entrou nesse meio tempo ainda é atendido)
                    lock (_trava)
                    {
                        if (fila.Count == 0 || fila.IsAddingCompleted) { if (_fila == fila) _fila = null; break; }
                    }
                    continue;
                }
            }
            catch (InvalidOperationException) { break; }
            RespostaPonte r;
            try
            {
                var janelas = AppWindows();
                r = janelas.Count == 0 ? RespostaPonte.Falhou(Lang.T("O app do Claude não está aberto.", "The Claude app isn't open.")) : Serve(t, janelas);
            }
            catch (ElementNotAvailableException) { r = RespostaPonte.Falhou(Lang.T("O app do Claude mudou a tela no meio; tenta de novo.", "The Claude app changed its screen midway; try again.")); }
            catch (Exception e) { r = RespostaPonte.Falhou(Lang.T("A ponte com o app falhou: ", "The bridge to the app failed: ") + e.Message); }
            if (Interlocked.Exchange(ref t.Feito, 1) == 0) t.Pronto(r);
        }
        lock (_trava) { if (_fila == fila) _fila = null; }
    }

    public void Dispose()
    {
        lock (_trava)
        {
            _fechada = true;
            _fila?.CompleteAdding();
            _fila = null;
        }
    }

    // ------------------------------------------------------------------ a árvore do app

    [ThreadStatic] private static int _pidDoApp;
    [ThreadStatic] private static IntPtr _janelaDoApp;

    /// <summary>
    /// The title of a window of the app: "Claude" alone, or since December 2026 the session on screen before it
    /// ("arrumar o build — Claude"). A window with one artifact is "Claude · its name" and has no session.
    /// </summary>
    internal static bool IsAppTitle(string title) =>
        title == "Claude" || title.EndsWith(" — Claude", StringComparison.Ordinal) || title.EndsWith(" – Claude", StringComparison.Ordinal)
        || title.EndsWith(" - Claude", StringComparison.Ordinal);

    /// <summary>The app's windows, front to back. The terminal's claude.exe has the same process name and no window.</summary>
    private static List<(IntPtr Janela, int Pid)> AppWindows()
    {
        var found = new List<(IntPtr, int)>();
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("claude")) using (p) pids.Add((uint)p.Id);
        if (pids.Count == 0) return found;
        var title = new StringBuilder(512);
        EnumFilhas f = (h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            title.Clear();
            GetWindowTextW(h, title, title.Capacity);
            if (IsAppTitle(title.ToString())) found.Add((h, (int)pid));
            return true;
        };
        EnumWindows(f, IntPtr.Zero);
        GC.KeepAlive(f);
        return found;
    }

    private static AutomationElement Enter((IntPtr Janela, int Pid) j)
    {
        _janelaDoApp = j.Janela;
        _pidDoApp = j.Pid;
        return AutomationElement.FromHandle(j.Janela);
    }

    /// <summary>With several windows open, reading joins them all and an action goes to the only one with that session.</summary>
    private static RespostaPonte Serve(Trabalho t, List<(IntPtr Janela, int Pid)> windows)
    {
        if (windows.Count == 1) return t.Fazer(Enter(windows[0]));
        var read = windows.Select(j => (Janela: j, Paineis: Paineis(Enter(j), 1200))).ToList();
        if (t.Target == null)
            return new RespostaPonte { Ok = true, Paineis = read.SelectMany(l => l.Paineis).Where(p => p.Nome != null || p.BotaoModelo != null).Select(p => p.Lido()).ToList() };
        var owners = read.Where(l => l.Paineis.Any(p => string.Equals(p.Nome, t.Target, StringComparison.OrdinalIgnoreCase))).ToList();
        return owners.Count == 1 ? t.Fazer(Enter(owners[0].Janela)) : RespostaPonte.Falhou(SEM_SESSAO);
    }

    private sealed class Painel
    {
        public string? Nome;
        public Rect Cabecalho = Rect.Empty;
        public Rect Area = Rect.Empty;
        public string? Modelo, Esforco, Permissao;
        public int? Nivel;
        public bool Ultracode, Foco;
        public AutomationElement? BotaoModelo, Prompt, BotaoPermissao;
        /// <summary>The quick button to another permission mode and the mode it goes to.</summary>
        public (AutomationElement Botao, string Modo)? Quick;
        /// <summary>The effort read from a button of its own, in the layouts that have one.</summary>
        public (string? Esforco, int? Nivel, bool Ultracode)? EffortButton;

        public PainelLido Lido() => new(Nome, Modelo, Esforco, Nivel, Ultracode, Permissao, Foco);
    }

    private static readonly Regex Renomear = new(@"^(.+), (renomear sess.o|rename session)$", RegexOptions.CultureInvariant);

    private static AutomationElement[] DoTipo(AutomationElement raiz, params ControlType[] tipos)
    {
        Condition c = tipos.Length == 1
            ? new PropertyCondition(AutomationElement.ControlTypeProperty, tipos[0])
            : new OrCondition(tipos.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        var achados = raiz.FindAll(TreeScope.Descendants, c);
        var r = new AutomationElement[achados.Count];
        achados.CopyTo(r, 0);
        return r;
    }

    private static bool Valido(Rect r) => !r.IsEmpty && !double.IsInfinity(r.X) && !double.IsNaN(r.X);
    private static Point Centro(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static Rect AreaDoPainel(AutomationElement cabecalho, List<Point> outros, AutomationElement raiz)
    {
        // sobe do cabeçalho até o maior bloco que não engole o cabeçalho de outro painel (qualquer arranjo da tela dividida)
        var area = cabecalho.Current.BoundingRectangle;
        var a = TreeWalker.ControlViewWalker.GetParent(cabecalho);
        while (a != null && !Automation.Compare(a, raiz))
        {
            var r = a.Current.BoundingRectangle;
            if (Valido(r))
            {
                if (outros.Any(o => r.Contains(o))) break;
                area = r;
            }
            a = TreeWalker.ControlViewWalker.GetParent(a);
        }
        return area;
    }

    private static readonly Condition ModeLine = new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
        new OrCondition(ModosDePermissao.ModeLines.Select(l => (Condition)new PropertyCondition(AutomationElement.NameProperty, l)).ToArray()));

    private static List<Painel> Paineis(AutomationElement raiz, int esperaMs = 4000)
    {
        var botoes = DoTipo(raiz, ControlType.Button);
        // primeira pergunta depois de um tempo: o Chromium ainda está montando a árvore de acessibilidade
        var fim = Environment.TickCount64 + esperaMs;
        while (!botoes.Any(b => Renomear.IsMatch(b.Current.Name ?? "") || BotaoDoModelo.EhBotao(b.Current.Name ?? "")) && Environment.TickCount64 < fim)
        {
            Thread.Sleep(300);
            botoes = DoTipo(raiz, ControlType.Button);
        }
        var cabecalhos = new List<(string Nome, Rect R, AutomationElement E)>();
        foreach (var b in botoes)
        {
            var m = Renomear.Match(b.Current.Name ?? "");
            if (!m.Success) continue;
            var r = b.Current.BoundingRectangle;
            if (Valido(r)) cabecalhos.Add((m.Groups[1].Value, r, b));
        }
        var paineis = new List<Painel>();
        foreach (var c in cabecalhos)
        {
            var outros = cabecalhos.Where(o => o.E != c.E).Select(o => Centro(o.R)).ToList();
            paineis.Add(new Painel { Nome = c.Nome, Cabecalho = c.R, Area = AreaDoPainel(c.E, outros, raiz) });
        }
        if (paineis.Count == 0) paineis.Add(new Painel());

        Painel? DoPainel(Rect r)
        {
            var ponto = Centro(r);
            foreach (var p in paineis) if (Valido(p.Area) && p.Area.Contains(ponto)) return p;
            // sem bloco que contenha: o cabeçalho mais perto em cima e à esquerda
            Painel? dono = null;
            foreach (var p in paineis)
            {
                if (!Valido(p.Cabecalho)) { dono ??= p; continue; }
                if (p.Cabecalho.X <= r.X + 40 && p.Cabecalho.Y <= r.Y + 10)
                    if (dono == null || !Valido(dono.Cabecalho) || p.Cabecalho.X > dono.Cabecalho.X || (p.Cabecalho.X == dono.Cabecalho.X && p.Cabecalho.Y > dono.Cabecalho.Y)) dono = p;
            }
            return dono;
        }

        foreach (var b in botoes)
        {
            var r = b.Current.BoundingRectangle;
            if (!Valido(r) || b.Current.IsOffscreen) continue;
            string n = b.Current.Name ?? "";
            if (BotaoDoModelo.EhBotao(n))
            {
                var p = DoPainel(r);
                if (p == null || p.BotaoModelo != null) continue;
                var (modelo, esforco, nivel, ultra) = BotaoDoModelo.Ler(n);
                p.Modelo = modelo; p.Esforco = esforco; p.Nivel = nivel; p.Ultracode = ultra; p.BotaoModelo = b;
            }
            else if (BotaoDoModelo.IsEffortButton(n))
            {
                if (DoPainel(r) is { EffortButton: null } p) p.EffortButton = BotaoDoModelo.ReadEffort(n);
            }
            else if (ModosDePermissao.EhBotao(n))
            {
                var p = DoPainel(r);
                if (p != null && p.Permissao == null) { p.Permissao = ModosDePermissao.WithoutTitle(n); p.BotaoPermissao = b; }
            }
            else if (ModosDePermissao.OfQuickButton(n) is { } modo)
            {
                if (DoPainel(r) is { Quick: null } p) p.Quick = (b, modo);
            }
        }
        foreach (var p in paineis)
            if (p.Nivel == null && p.EffortButton is { } e) { p.Esforco = e.Esforco; p.Nivel = e.Nivel; p.Ultracode |= e.Ultracode; }
        // no button with the mode: it may be a line of text (looked up by its exact words, a chat has thousands of others)
        if (paineis.Any(p => p.Permissao == null && p.BotaoModelo != null))
            foreach (AutomationElement t in raiz.FindAll(TreeScope.Descendants, ModeLine))
            {
                var r = t.Current.BoundingRectangle;
                if (Valido(r) && DoPainel(r) is { Permissao: null } p) p.Permissao = ModosDePermissao.WithoutTitle(t.Current.Name);
            }
        foreach (var c in DoTipo(raiz, ControlType.Edit))
        {
            if (c.Current.Name != "Prompt" || c.Current.IsOffscreen) continue;
            var p = DoPainel(c.Current.BoundingRectangle);
            if (p != null && p.Prompt == null) { p.Prompt = c; p.Foco = c.Current.HasKeyboardFocus; }
        }
        return paineis;
    }

    /// <summary>Só o painel com esse nome: mandar mensagem ou trocar modelo na sessão errada é pior que falhar.</summary>
    private static Painel? Escolher(List<Painel> paineis, string alvo)
    {
        var achados = paineis.Where(p => p.Nome != null && string.Equals(p.Nome, alvo, StringComparison.OrdinalIgnoreCase)).ToList();
        // duas sessões com o mesmo nome na tela: não dá para saber qual é, então nenhuma
        return achados.Count == 1 ? achados[0] : null;
    }

    private static string SEM_SESSAO => Lang.T("Não achei essa sessão aberta na tela do app do Claude (ou tem duas com o mesmo nome).", "Couldn't find this session open in the Claude app (or there are two with the same name).");

    private static T? Esperar<T>(Func<T?> f, int ms) where T : class
    {
        var fim = Environment.TickCount64 + ms;
        while (true)
        {
            var r = f();
            if (r != null || Environment.TickCount64 >= fim) return r;
            Thread.Sleep(60);
        }
    }

    private static AutomationElement? MenuChamado(AutomationElement raiz, string nome) =>
        DoTipo(raiz, ControlType.Menu).FirstOrDefault(m => m.Current.Name == nome);

    /// <summary>The open model menu: by the button's exact name, else by the "Modelo:"/"Model:" prefix (the name changes when Ultracode flips).</summary>
    private static AutomationElement? MenuDoModelo(AutomationElement raiz, string? nome)
    {
        var menus = DoTipo(raiz, ControlType.Menu);
        return (nome != null ? menus.FirstOrDefault(m => m.Current.Name == nome) : null)
            ?? menus.FirstOrDefault(m => BotaoDoModelo.EhMenuDoModelo(m.Current.Name ?? ""));
    }

    private static AutomationElement[] ItensDoMenu(AutomationElement menu, ControlType tipo) =>
        menu.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, tipo))
            .Cast<AutomationElement>().OrderBy(e => e.Current.BoundingRectangle.Y).ToArray();

    private static (ExpandCollapsePattern? Exp, AutomationElement? Menu) AbrirMenuDoModelo(AutomationElement raiz, Painel p)
    {
        if (p.BotaoModelo == null) return (null, null);
        var exp = (ExpandCollapsePattern)p.BotaoModelo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        if (exp.Current.ExpandCollapseState != ExpandCollapseState.Expanded) exp.Expand();
        string? nome = null;
        try { nome = p.BotaoModelo.Current.Name; } catch (Exception) { }
        return (exp, Esperar(() => MenuDoModelo(raiz, nome), 1500));
    }

    private static void FecharMenu(ExpandCollapsePattern? exp)
    {
        try { if (exp != null && exp.Current.ExpandCollapseState == ExpandCollapseState.Expanded) exp.Collapse(); }
        catch (Exception) { }
    }

    /// <summary>
    /// Opens a submenu. First the item's MSAA default action (a click for Chromium, which opens the submenu wherever the
    /// real cursor is). Then the old hover paths: a WM_MOUSEMOVE posted to the app's render widget, then through the
    /// window under the point. The hover alone failed on 01/11/2026 whenever the real cursor was over the island (the
    /// app got the move and then lost the pointer again). <paramref name="achouItem"/> tells "the item is not in the
    /// menu" apart from "it did not open".
    /// </summary>
    private static AutomationElement? AbrirSubmenu(AutomationElement raiz, AutomationElement menu, Func<string, bool> qual, out bool achouItem)
    {
        var item = ItensDoMenu(menu, ControlType.MenuItem).FirstOrDefault(i => qual(i.Current.Name ?? ""));
        achouItem = item != null;
        if (item == null) return null;
        string nome = item.Current.Name;
        var ja = MenuChamado(raiz, nome);
        if (ja != null) return ja;
        var antes = DoTipo(raiz, ControlType.Menu);
        AutomationElement? Aberto() => MenuChamado(raiz, nome) ?? NewMenu(raiz, antes);
        if (MsaaClicarItem(_janelaDoApp, nome))
        {
            // the click alone only focuses the trigger; the Right arrow on the focused trigger opens the submenu
            Thread.Sleep(150);
            var porClique = Aberto();
            if (porClique != null) return porClique;
            if (TeclaNoRenderizador(_janelaDoApp, 0x27))
            {
                var porTecla = Esperar(Aberto, 1500);
                if (porTecla != null) return porTecla;
            }
        }
        var c = Centro(item.Current.BoundingRectangle);
        int x = (int)c.X, y = (int)c.Y;
        if (PassarNoRenderizador(_janelaDoApp, x, y))
        {
            var sub = Esperar(Aberto, 1200);
            if (sub != null) return sub;
        }
        if (PassarPeloPonto(x, y, _pidDoApp)) return Esperar(Aberto, 1200);
        return null;
    }

    private static AutomationElement? NewMenu(AutomationElement raiz, AutomationElement[] antes) =>
        DoTipo(raiz, ControlType.Menu).FirstOrDefault(m => !antes.Any(a => Automation.Compare(a, m)));

    private static AutomationElement? AbrirSubmenu(AutomationElement raiz, AutomationElement menu, Func<string, bool> qual) =>
        AbrirSubmenu(raiz, menu, qual, out _);

    // ------------------------------------------------------------------ the effort submenu

    private static string ESFORCO_NAO_ABRIU => Lang.T("Deixe o app do Claude visível para trocar o esforço.", "Keep the Claude app visible to change the effort.");
    private static string ESFORCO_SUMIU => Lang.T("O menu do app não tem mais o item de esforço; a ponte precisa ser atualizada.", "The app's menu no longer has the effort item; the bridge needs an update.");

    /// <summary>The Ultracode toggle: TogglePattern on any control type (CheckBox, Button for role=switch, MenuItem).</summary>
    private sealed class Interruptor
    {
        public AutomationElement? Elemento;
        public TogglePattern? Toggle;
        public Accessibility.IAccessible? Msaa;
        public int MsaaFilho;

        public bool? Ligado()
        {
            try
            {
                if (Toggle != null) return Toggle.Current.ToggleState == ToggleState.On;
                if (Msaa != null) return Msaa.get_accState(MsaaFilho) is int st && (st & (0x10 | 0x08)) != 0; // CHECKED | PRESSED
            }
            catch (Exception) { }
            return null;
        }

        public void Alternar()
        {
            if (Toggle != null) Toggle.Toggle();
            else Msaa?.accDoDefaultAction(MsaaFilho);
        }
    }

    private static Interruptor? AcharUltracode(AutomationElement sub, AutomationElement? menu)
    {
        var comToggle = new AndCondition(
            new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        foreach (var onde in new[] { sub, menu })
        {
            if (onde == null) continue;
            foreach (AutomationElement e in onde.FindAll(TreeScope.Descendants, comToggle))
            {
                if (!BotaoDoModelo.EhUltracode(e.Current.Name ?? "")) continue;
                try { return new Interruptor { Elemento = e, Toggle = (TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern) }; }
                catch (Exception) { }
            }
        }
        // no TogglePattern: the MSAA state and default action of the same node (only if UIA shows it in the submenu)
        bool existe = sub.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
            .Any(e => BotaoDoModelo.EhUltracode(e.Current.Name ?? "") && e.Current.ControlType != ControlType.Text);
        if (!existe) return null;
        var (acc, filho) = MsaaUltracode(_janelaDoApp);
        return acc != null ? new Interruptor { Msaa = acc, MsaaFilho = filho } : null;
    }

    private static int? NivelMarcado(AutomationElement[] radios)
    {
        for (int k = 0; k < radios.Length; k++)
            try { if (((SelectionItemPattern)radios[k].GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected) return k; } catch (Exception) { }
        return null;
    }

    /// <summary>The panel read again after an action, with the Ultracode state that the submenu showed (it is the source of truth).</summary>
    private static PainelLido? Depois(AutomationElement raiz, string alvo, bool? ultra)
    {
        var lido = Escolher(Paineis(raiz), alvo)?.Lido();
        if (lido == null || ultra is not bool u || lido.Ultracode == u) return lido;
        return lido with { Ultracode = u, Esforco = BotaoDoModelo.Juntar(BotaoDoModelo.BaseDe(lido.Esforco), u) };
    }

    // ------------------------------------------------------------------ ações

    private static RespostaPonte Ler(AutomationElement raiz) =>
        new() { Ok = true, Paineis = Paineis(raiz).Select(p => p.Lido()).ToList() };

    private static RespostaPonte Modelo(AutomationElement raiz, string alvo, string valor)
    {
        var p = Escolher(Paineis(raiz), alvo);
        if (p?.BotaoModelo == null) return RespostaPonte.Falhou(SEM_SESSAO);
        var (exp, menu) = AbrirMenuDoModelo(raiz, p);
        if (menu == null) { FecharMenu(exp); return RespostaPonte.Falhou(Lang.T("O menu de modelo não abriu.", "The model menu didn't open.")); }
        var opcoes = new List<string>();
        AutomationElement? item = null;
        void Procurar(AutomationElement m)
        {
            foreach (var r in ItensDoMenu(m, ControlType.RadioButton))
            {
                string n = BotaoDoModelo.ModelName(r.Current.Name ?? "");
                if (n.Length > 0 && !opcoes.Contains(n)) opcoes.Add(n);
                if (item == null && string.Equals(n, valor, StringComparison.OrdinalIgnoreCase)) item = r;
            }
        }
        Procurar(menu);
        if (item == null)
        {
            var mais = AbrirSubmenu(raiz, menu, n => n.StartsWith("Mais modelos", StringComparison.Ordinal) || n.StartsWith("More models", StringComparison.Ordinal));
            if (mais != null) Procurar(mais);
        }
        if (item == null)
        {
            FecharMenu(exp);
            return new RespostaPonte { Ok = false, Erro = Lang.T($"O modelo {valor} não está no menu do app.", $"The model {valor} isn't in the app's menu."), Opcoes = opcoes };
        }
        ((InvokePattern)item.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(500);
        FecharMenu(exp);
        var depois = Escolher(Paineis(raiz), alvo);
        return new RespostaPonte { Ok = true, Painel = depois?.Lido(), Opcoes = opcoes };
    }

    /// <summary>Opens the model menu and the effort submenu of the panel; on failure, the user-facing error.</summary>
    private static (ExpandCollapsePattern? Exp, AutomationElement? Menu, AutomationElement? Sub, string? Erro) AbrirEsforco(AutomationElement raiz, Painel p)
    {
        var (exp, menu) = AbrirMenuDoModelo(raiz, p);
        if (menu == null) { FecharMenu(exp); return (null, null, null, Lang.T("O menu de modelo não abriu.", "The model menu didn't open.")); }
        var sub = AbrirSubmenu(raiz, menu, BotaoDoModelo.EhEsforco, out bool achou);
        if (sub == null) { FecharMenu(exp); return (null, null, null, achou ? ESFORCO_NAO_ABRIU : ESFORCO_SUMIU); }
        return (exp, menu, sub, null);
    }

    /// <summary>Base level 0..4: Invoke on the radio of that index; the Ultracode toggle is left as it is.</summary>
    private static RespostaPonte Esforco(AutomationElement raiz, string alvo, int nivel)
    {
        nivel = Math.Clamp(nivel, 0, BotaoDoModelo.Niveis.Length - 1);
        var p = Escolher(Paineis(raiz), alvo);
        if (p?.BotaoModelo == null) return RespostaPonte.Falhou(SEM_SESSAO);
        var (exp, menu, sub, erro) = AbrirEsforco(raiz, p);
        if (sub == null) return RespostaPonte.Falhou(erro!);
        var radios = ItensDoMenu(sub, ControlType.RadioButton);
        int k = BotaoDoModelo.LevelItem(radios.Select(r => r.Current.Name ?? "").ToList(), nivel);
        if (k < 0)
        {
            FecharMenu(exp);
            string quer = BotaoDoModelo.Rotulos[nivel];
            return RespostaPonte.Falhou(Lang.T($"O app não oferece o esforço {quer} para esse modelo ({radios.Length} níveis no menu).", $"The app doesn't offer the {quer} effort for this model ({radios.Length} levels in the menu)."));
        }
        bool? ultra = AcharUltracode(sub, menu)?.Ligado();
        if (NivelMarcado(radios) != k)
        {
            ((InvokePattern)radios[k].GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(400);
        }
        FecharMenu(exp);
        Thread.Sleep(150);
        return new RespostaPonte { Ok = true, Painel = Depois(raiz, alvo, ultra) };
    }

    /// <summary>Ultracode on or off: reads the toggle and flips it only when it differs; the base level is left as it is.</summary>
    private static RespostaPonte Ultracode(AutomationElement raiz, string alvo, bool ligar)
    {
        var p = Escolher(Paineis(raiz), alvo);
        if (p?.BotaoModelo == null) return RespostaPonte.Falhou(SEM_SESSAO);
        var (exp, menu, sub, erro) = AbrirEsforco(raiz, p);
        if (sub == null) return RespostaPonte.Falhou(erro!);
        var chave = AcharUltracode(sub, menu);
        if (chave == null)
        {
            FecharMenu(exp);
            return RespostaPonte.Falhou(Lang.T("Não achei o Ultracode no menu de esforço do app; a ponte precisa ser atualizada.", "Couldn't find Ultracode in the app's effort menu; the bridge needs an update."));
        }
        bool? agora = chave.Ligado();
        if (agora != ligar)
        {
            chave.Alternar();
            Thread.Sleep(300);
            agora = chave.Ligado();
            if (agora == null)
            {
                // flipping it closed or rebuilt the menu: open it again (by prefix, the button got a new name) and read
                FecharMenu(exp);
                Thread.Sleep(150);
                var p2 = Escolher(Paineis(raiz), alvo) ?? p;
                (exp, menu, sub, _) = AbrirEsforco(raiz, p2);
                agora = sub != null ? AcharUltracode(sub, menu)?.Ligado() : null;
            }
        }
        FecharMenu(exp);
        Thread.Sleep(150);
        var depois = Depois(raiz, alvo, agora);
        if (agora is bool a && a != ligar)
            return new RespostaPonte { Ok = false, Painel = depois, Erro = Lang.T("O app não aceitou a troca do Ultracode.", "The app didn't accept the Ultracode change.") };
        return new RespostaPonte { Ok = true, Painel = depois };
    }

    /// <summary>
    /// The session's permission mode: reads the list of modes and, with a mode given, picks it. The list is behind the
    /// mode's own button or, in the app of December 2026, in the "+" menu of the message field; there, the mode of the
    /// quick button ("Alternar para Automático") takes one click and no menu. The menu is closed either way.
    /// </summary>
    private static RespostaPonte ModoDePermissao(AutomationElement raiz, string alvo, string? modo)
    {
        var p = Escolher(Paineis(raiz), alvo);
        if (p == null) return RespostaPonte.Falhou(SEM_SESSAO);
        if (modo != null && p.Quick is { } troca && troca.Modo == ModosDePermissao.DoBotao(modo)
            && troca.Botao.TryGetCurrentPattern(InvokePattern.Pattern, out object direto))
        {
            ((InvokePattern)direto).Invoke();
            Thread.Sleep(500);
            return ModeAfterSwitch(raiz, alvo, modo, new List<string>());
        }
        var (exp, menu, erro) = OpenModes(raiz, p);
        if (menu == null) { FecharMenu(exp); return RespostaPonte.Falhou(erro!); }
        var itens = menu.FindAll(TreeScope.Descendants, new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton)))
            .Cast<AutomationElement>().OrderBy(e => e.Current.BoundingRectangle.Y).ToList();
        var opcoes = itens.Select(i => i.Current.Name ?? "").Where(n => n.Length > 0).Distinct().ToList();
        if (modo == null)
        {
            FecharMenu(exp);
            if (exp == null) TeclaNoRenderizador(_janelaDoApp, 0x1B);
            return new RespostaPonte { Ok = true, Painel = p.Lido(), Opcoes = opcoes };
        }
        // by the mode it stands for: the app has renamed them ("Plano" became "Planejamento")
        string? quer = ModosDePermissao.DoBotao(modo);
        var item = itens.FirstOrDefault(i => string.Equals(i.Current.Name, modo, StringComparison.OrdinalIgnoreCase))
            ?? itens.FirstOrDefault(i => quer != null ? ModosDePermissao.DoBotao(i.Current.Name) == quer : (i.Current.Name ?? "").StartsWith(modo, StringComparison.OrdinalIgnoreCase));
        if (item == null)
        {
            FecharMenu(exp);
            return new RespostaPonte { Ok = false, Erro = Lang.T($"O modo {modo} não está no menu do app.", $"The mode {modo} isn't in the app's menu."), Opcoes = opcoes };
        }
        if (item.TryGetCurrentPattern(InvokePattern.Pattern, out object inv)) ((InvokePattern)inv).Invoke();
        else if (item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object sel)) ((SelectionItemPattern)sel).Select();
        Thread.Sleep(400);
        FecharMenu(exp);
        Thread.Sleep(150);
        return ModeAfterSwitch(raiz, alvo, modo, opcoes);
    }

    /// <summary>The panel read again after a switch. The app may keep the old mode on screen (it only takes some when the session stops): that is not a success.</summary>
    private static RespostaPonte ModeAfterSwitch(AutomationElement raiz, string alvo, string modo, List<string> opcoes)
    {
        var read = Escolher(Paineis(raiz), alvo)?.Lido();
        string? now = ModosDePermissao.DoBotao(read?.Permissao);
        if (now == null || now == ModosDePermissao.DoBotao(modo)) return new RespostaPonte { Ok = true, Painel = read, Opcoes = opcoes };
        string shown = ModosDePermissao.Rotulo(now);
        return new RespostaPonte { Ok = false, Painel = read, Opcoes = opcoes, Erro = Lang.T($"O app ainda mostra {shown}.", $"The app still shows {shown}.") };
    }

    /// <summary>Opens the list of permission modes of the panel; on failure, the user-facing error.</summary>
    private static (ExpandCollapsePattern? Exp, AutomationElement? Menu, string? Erro) OpenModes(AutomationElement raiz, Painel p)
    {
        var button = p.BotaoPermissao ?? PlusButton(raiz, p);
        if (button == null) return (null, null, Lang.T("Não achei o botão de permissões dessa sessão no app.", "Couldn't find this session's permissions button in the app."));
        ExpandCollapsePattern? exp = null;
        var before = DoTipo(raiz, ControlType.Menu);
        try
        {
            if (button.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object pat))
            {
                exp = (ExpandCollapsePattern)pat;
                if (exp.Current.ExpandCollapseState != ExpandCollapseState.Expanded) exp.Expand();
            }
            else ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }
        catch (Exception e) { return (exp, null, Lang.T("O botão de permissões não abriu: ", "The permissions button didn't open: ") + e.Message); }
        // the menu that appeared (any new one), else one named after the button
        string name = button.Current.Name ?? "";
        var menu = Esperar(() => NewMenu(raiz, before), 1500) ?? MenuChamado(raiz, name);
        string didNotOpen = Lang.T("O menu de permissões não abriu.", "The permissions menu didn't open.");
        if (menu == null) return (exp, null, didNotOpen);
        if (p.BotaoPermissao != null) return (exp, menu, null);
        var modes = AbrirSubmenu(raiz, menu, ModosDePermissao.IsPlusMenuItem, out bool found);
        return (exp, modes, modes != null ? null : found ? didNotOpen
            : Lang.T("O menu do app não tem mais o modo de permissão; a ponte precisa ser atualizada.", "The app's menu no longer has the permission mode; the bridge needs an update."));
    }

    /// <summary>The "+" button of the panel's message field: the menu button with that name closest to the field.</summary>
    private static AutomationElement? PlusButton(AutomationElement raiz, Painel p)
    {
        if (p.Prompt == null) return null;
        var field = Centro(p.Prompt.Current.BoundingRectangle);
        var name = new OrCondition(new PropertyCondition(AutomationElement.NameProperty, "Adicionar"), new PropertyCondition(AutomationElement.NameProperty, "Add"));
        var menuButton = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), name,
            new PropertyCondition(AutomationElement.IsExpandCollapsePatternAvailableProperty, true), new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        return raiz.FindAll(TreeScope.Descendants, menuButton).Cast<AutomationElement>()
            .Where(b => !Valido(p.Area) || p.Area.Contains(Centro(b.Current.BoundingRectangle)))
            .OrderBy(b => (Centro(b.Current.BoundingRectangle) - field).LengthSquared).FirstOrDefault();
    }

    private static RespostaPonte Mandar(AutomationElement raiz, string alvo, string texto)
    {
        var p = Escolher(Paineis(raiz), alvo);
        if (p?.Prompt == null) return RespostaPonte.Falhou(p == null ? SEM_SESSAO : Lang.T("Não achei o campo de mensagem dessa sessão no app do Claude.", "Couldn't find this session's message field in the Claude app."));
        var valor = (ValuePattern)p.Prompt.GetCurrentPattern(ValuePattern.Pattern);
        string rascunho = valor.Current.Value ?? "";
        var area = Valido(p.Area) ? p.Area : p.Prompt.Current.BoundingRectangle;
        valor.SetValue(texto);
        // o botão Enviar só existe com texto no campo, dentro do mesmo painel
        var enviar = Esperar(() => DoTipo(raiz, ControlType.Button).FirstOrDefault(b =>
            (b.Current.Name is "Enviar" or "Send") && !b.Current.IsOffscreen && b.Current.IsEnabled && area.Contains(Centro(b.Current.BoundingRectangle))), 2500);
        if (enviar == null)
        {
            valor.SetValue(rascunho);
            return RespostaPonte.Falhou(Lang.T("O app não aceitou o texto (o botão Enviar não apareceu).", "The app didn't accept the text (the Send button didn't show up)."));
        }
        ((InvokePattern)enviar.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(500);
        // devolve o rascunho que já estava no campo
        if (rascunho.Trim().Length > 0) valor.SetValue(rascunho);
        return new RespostaPonte { Ok = true, Painel = p.Lido() };
    }

    // ------------------------------------------------------------------ hover sem mexer no cursor

    [StructLayout(LayoutKind.Sequential)] private struct PONTO { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RET { public int Esq, Topo, Dir, Base; }
    private delegate bool EnumFilhas(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(PONTO p);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr h, ref PONTO p);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr pai, EnumFilhas f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumFilhas f, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint qual);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RET r);

    /// <summary>The app's Chromium render widget (Chrome_RenderWidgetHostHWND child of the main window) under the point, or the largest visible one.</summary>
    private static IntPtr Renderizador(IntPtr janela, int x, int y)
    {
        if (janela == IntPtr.Zero) return IntPtr.Zero;
        IntPtr noPonto = IntPtr.Zero, maior = IntPtr.Zero;
        long area = 0;
        var nome = new StringBuilder(64);
        EnumFilhas f = (h, _) =>
        {
            nome.Clear();
            GetClassNameW(h, nome, nome.Capacity);
            if (nome.ToString() != "Chrome_RenderWidgetHostHWND" || !IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
            if (x >= r.Esq && x < r.Dir && y >= r.Topo && y < r.Base) { noPonto = h; return false; }
            long a = (long)(r.Dir - r.Esq) * (r.Base - r.Topo);
            if (a > area) { area = a; maior = h; }
            return true;
        };
        EnumChildWindows(janela, f, IntPtr.Zero);
        GC.KeepAlive(f);
        return noPonto != IntPtr.Zero ? noPonto : maior;
    }

    private static void Postar(IntPtr h, int x, int y)
    {
        var c = new PONTO { X = x, Y = y };
        ScreenToClient(h, ref c);
        for (int i = 0; i < 2; i++)
        {
            int cx = c.X + i * 2;
            PostMessageW(h, 0x0200, IntPtr.Zero, (IntPtr)((c.Y << 16) | (cx & 0xFFFF)));
            Thread.Sleep(40);
        }
    }

    /// <summary>
    /// A key (WM_KEYDOWN and WM_KEYUP) posted to the app's render widget: Chromium hands it to the focused element even
    /// with the app in the background. Tested on 01/11/2026 with the Right arrow on the focused effort trigger.
    /// </summary>
    private static bool TeclaNoRenderizador(IntPtr janela, int vk)
    {
        var h = Renderizador(janela, int.MinValue, int.MinValue);
        if (h == IntPtr.Zero) return false;
        // repeat count 1, scan code of the arrow (0x4D) with the extended bit; key up also has the previous and transition bits
        PostMessageW(h, 0x0100, (IntPtr)vk, (IntPtr)0x014D0001);
        Thread.Sleep(30);
        PostMessageW(h, 0x0101, (IntPtr)vk, unchecked((IntPtr)(int)0xC14D0001));
        return true;
    }

    /// <summary>Hover at (x, y) of the screen sent straight to the app's render widget, even with another window on top.</summary>
    private static bool PassarNoRenderizador(IntPtr janela, int x, int y)
    {
        var h = Renderizador(janela, x, y);
        if (h == IntPtr.Zero) return false;
        Postar(h, x, y);
        return true;
    }

    /// <summary>Old path: move o "mouse" do app para (x, y) da tela pela janela que está no ponto, só se for do app.</summary>
    private static bool PassarPeloPonto(int x, int y, int pidDoApp)
    {
        var p = new PONTO { X = x, Y = y };
        var h = WindowFromPoint(p);
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out uint pid);
        if (pid != (uint)pidDoApp) return false;
        Postar(h, x, y);
        return true;
    }

    // ------------------------------------------------------------------ MSAA fallback for the Ultracode toggle

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? obj);
    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(Accessibility.IAccessible pai, int inicio, int quantos,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object?[] filhos, out int obtidos);

    /// <summary>
    /// Finds the Ultracode node through MSAA (for when UIA has no TogglePattern on it). Walks the render widget's tree
    /// from the last child (Chromium puts the open menus at the end of the page), with a node and time budget.
    /// </summary>
    private static (Accessibility.IAccessible? Acc, int Filho) MsaaUltracode(IntPtr janela) => MsaaAchar(janela, EhChaveMsaa);

    /// <summary>The first MSAA node (from the end of the page) that matches, with a node and time budget.</summary>
    private static (Accessibility.IAccessible? Acc, int Filho) MsaaAchar(IntPtr janela, Func<Accessibility.IAccessible, int, bool> qual)
    {
        var rw = Renderizador(janela, int.MinValue, int.MinValue);
        if (rw == IntPtr.Zero) return (null, 0);
        var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
        if (AccessibleObjectFromWindow(rw, 0xFFFFFFFC, ref iid, out var raiz) != 0 || raiz is not Accessibility.IAccessible acc) return (null, 0);
        var pilha = new Stack<Accessibility.IAccessible>();
        pilha.Push(acc);
        int visitados = 0;
        var fim = Environment.TickCount64 + 1500;
        while (pilha.Count > 0 && visitados < 6000 && Environment.TickCount64 < fim)
        {
            var no = pilha.Pop();
            visitados++;
            try
            {
                if (qual(no, 0)) return (no, 0);
                int n = no.accChildCount;
                if (n <= 0) continue;
                var filhos = new object?[n];
                if (AccessibleChildren(no, 0, n, filhos, out int obtidos) < 0) continue;
                // pushed in order, popped from the last child
                for (int i = 0; i < obtidos; i++)
                {
                    if (filhos[i] is Accessibility.IAccessible f) pilha.Push(f);
                    else if (filhos[i] is int id && qual(no, id)) return (no, id);
                }
            }
            catch (Exception) { }
        }
        return (null, 0);
    }

    /// <summary>
    /// The menu item's default action, which for Chromium is a click: the submenu trigger opens on click, so this needs
    /// no mouse at all. Only a menu item (role 0x0C) with exactly that name.
    /// </summary>
    private static bool MsaaClicarItem(IntPtr janela, string nome)
    {
        var (acc, filho) = MsaaAchar(janela, (no, f) => no.get_accName(f) is string n && n == nome && no.get_accRole(f) is int papel && papel == 0x0C);
        if (acc == null) return false;
        try { acc.accDoDefaultAction(filho); return true; }
        catch (Exception) { return false; }
    }

    private static bool EhChaveMsaa(Accessibility.IAccessible no, int filho)
    {
        if (no.get_accName(filho) is not string nome || !BotaoDoModelo.EhUltracode(nome)) return false;
        // only switch-like roles: a link or text with that name in a chat must never get the default action
        return no.get_accRole(filho) is int papel && papel is 0x2C or 0x2B or 0x0C;
    }
}
