using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows.Forms;

namespace Ilha.Configuracoes;

/// <summary>
/// Dono da tela de configurações (<see cref="JanelaDeConfiguracoes"/>). Registra o atalho "configuracoes", sem
/// combinação por padrão (a pessoa escolhe uma na própria tela), que abre a janela. O menu da bandeja abre pelo
/// <see cref="JanelaDeConfiguracoes.Mostrar"/> direto.
/// </summary>
[Modulo("configuracoes", "Tela de configurações", English = "Settings window")]
internal sealed class ModuloConfiguracoes : Modulo
{
    protected override void Iniciar(JsonObject cfg)
    {
        S.Atalhos.Registrar("configuracoes", new Atalho { Mods = 0, Tecla = 0 }, Abrir);
    }

    private void Abrir()
    {
        var c = S.Config();
        JanelaDeConfiguracoes.Mostrar(S.Config, nova => nova.Salvar(), JanelaDeConfiguracoes.ModulosDaConfig(c), AtalhosRegistrados(S.Atalhos));
    }

    /// <summary>
    /// Nome e combinação padrão de cada atalho que os módulos registraram. O núcleo ainda não expõe isso, então lê
    /// o dicionário interno do Atalhos por reflexão (só leitura); se o campo mudar de nome, volta null e a tela mostra
    /// só os atalhos já trocados na config.
    /// </summary>
    public static IReadOnlyDictionary<string, Atalho>? AtalhosRegistrados(Atalhos atalhos) => atalhos.Padroes;

    // ------------------------------------------------------------------ autoteste

    public enum Lado { Esquerda, Centro, Direita }

    /// <summary>Uma config de módulo com todos os tipos que o formulário sabe editar, e um que ele não sabe.</summary>
    public sealed class ConfigDeTeste
    {
        [JsonPropertyName("ligar")] public bool Ligar { get; set; } = true;
        [Range(1, 10)] [JsonPropertyName("vezes")] public int Vezes { get; set; } = 3;
        [JsonPropertyName("fator")] public double Fator { get; set; } = 0.25;
        [DisplayName("Nome bonito")] [JsonPropertyName("nome")] public string Nome { get; set; } = "x";
        [JsonPropertyName("lado")] public Lado Lado { get; set; } = Lado.Centro;
        [Description("Um por linha")] [JsonPropertyName("itens")] public List<string> Itens { get; set; } = new() { "a", "b" };
        [JsonPropertyName("mapa")] public Dictionary<string, int> Mapa { get; set; } = new() { ["k"] = 1 };
        [JsonIgnore] public int Escondido { get; set; }
    }

    /// <summary>[Label]/[Help] next to [DisplayName]/[Description]: the bilingual ones must win.</summary>
    public sealed class LanguageTestConfig
    {
        [Label("Rótulo em português", "English label")] [DisplayName("Perde")] [Help("Ajuda em português", "English help")] [Description("Perde")]
        [JsonPropertyName("bilingual")] public bool Bilingual { get; set; }
    }

    /// <summary>4.1.0: Bodycam added once to a saved list, and the images zip unpacked only where it may.</summary>
    private static void TestNewGamesAndImages(Action<string, bool, string> ok)
    {
        // a config of 4.0.x: its own list without Bodycam, no jogosOferecidos
        var old = System.Text.Json.JsonSerializer.Deserialize<Config>("""{"jogosCompetitivos":["cs2.exe","bf6.exe"]}""", Config.Json)!;
        bool changed = old.AcrescentarJogosNovos();
        ok("jogos: config antiga ganha o Bodycam uma vez", changed && old.JogosCompetitivos.Contains("Bodycam-Win64-Shipping.exe")
            && old.JogosOferecidos.Contains("Bodycam-Win64-Shipping.exe") && !old.AcrescentarJogosNovos(), string.Join(",", old.JogosCompetitivos));
        old.JogosCompetitivos.Remove("Bodycam-Win64-Shipping.exe");
        ok("jogos: tirado por ele, o Bodycam não volta", !old.AcrescentarJogosNovos() && !old.JogosCompetitivos.Contains("Bodycam-Win64-Shipping.exe"), "");
        var fresh = new Config();
        fresh.AcrescentarJogosNovos();
        ok("jogos: config nova tem o Bodycam uma vez só", fresh.JogosCompetitivos.Count(j => j.StartsWith("Bodycam", StringComparison.OrdinalIgnoreCase)) == 1, "");
        var typed = System.Text.Json.JsonSerializer.Deserialize<Config>("""{"jogosCompetitivos":["bodycam-win64-shipping"]}""", Config.Json)!;
        typed.AcrescentarJogosNovos();
        ok("jogos: escrito sem .exe não duplica", typed.JogosCompetitivos.Count == 1, string.Join(",", typed.JogosCompetitivos));
        ok("jogos: nome e horas do Bodycam", Games.Match.NameOf("bodycam-win64-shipping") == "Bodycam" && Games.Playtime.SteamApp("bodycam-win64-shipping") == 2406770, "");

        // 4.7.0: Codex goes into the order the same way, next to Claude Code wherever that is
        static Config Order(string list) => System.Text.Json.JsonSerializer.Deserialize<Config>("{\"prioridades\":[" + list + "]}", Config.Json)!;
        var saved = Order("\"midia\",\"claude\",\"timer\"");
        ok("order: a saved one gets Codex right after Claude Code, once", saved.AddNewPriorities() && saved.Prioridades.SequenceEqual(new[] { "midia", "claude", "codex", "timer" })
            && !saved.AddNewPriorities(), string.Join(",", saved.Prioridades));
        saved.Prioridades.Remove("codex");
        ok("order: taken out by hand, it stays out", !saved.AddNewPriorities() && !saved.Prioridades.Contains("codex"), "");
        var without = Order("\"timer\"");
        ok("order: with no Claude Code in it, Codex goes last", without.AddNewPriorities() && without.Prioridades.SequenceEqual(new[] { "timer", "codex" }), string.Join(",", without.Prioridades));
        var untouched = new Config();
        untouched.AddNewPriorities();
        ok("order: a new config has Codex once", untouched.Prioridades.Count(p => p == "codex") == 1, string.Join(",", untouched.Prioridades));
        var kept = System.Text.Json.JsonSerializer.Deserialize<Config>(System.Text.Json.JsonSerializer.Serialize(saved, Config.Json), Config.Json)!;
        ok("order: what was offered survives saving and reading", !kept.AddNewPriorities(), "");

        string dir = Path.Combine(Path.GetTempPath(), "ilha-imagens-teste-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string zip = Path.Combine(dir, "pacote.zip"), dest = Path.Combine(dir, "imagens");
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                void Put(string name, string text)
                {
                    using var w = new StreamWriter(z.CreateEntry(name).Open());
                    w.Write(text);
                }
                Put("FelipeWASD83-ilha-imagens-abc123/fones/airpods.png", "foto");
                Put("FelipeWASD83-ilha-imagens-abc123/fones/FONTES.md", "fontes");
                Put("FelipeWASD83-ilha-imagens-abc123/logos/claude-loop.png", "faixa");
                Put("FelipeWASD83-ilha-imagens-abc123/README.md", "leia");
                Put("FelipeWASD83-ilha-imagens-abc123/logos/../../fora.png", "mal");
                Put("FelipeWASD83-ilha-imagens-abc123/logos/sub/fundo.png", "sub");
                Put("FelipeWASD83-ilha-imagens-abc123/fones/virus.exe", "exe");
                Put("FelipeWASD83-ilha-imagens-abc123/outra/x.png", "x");
            }
            int n = ImageDownload.Unpack(zip, dest);
            ok("imagens: só as PNG de fones e logos e o FONTES.md, sem sair da pasta",
                n == 3 && File.ReadAllText(Path.Combine(dest, "fones", "airpods.png")) == "foto" && File.Exists(Path.Combine(dest, "fones", "FONTES.md"))
                && File.Exists(Path.Combine(dest, "logos", "claude-loop.png")) && !File.Exists(Path.Combine(dir, "fora.png")) && !File.Exists(Path.Combine(dest, "README.md"))
                && !Directory.Exists(Path.Combine(dest, "logos", "sub")) && !File.Exists(Path.Combine(dest, "fones", "virus.exe")) && !Directory.Exists(Path.Combine(dest, "outra"))
                && !Directory.EnumerateFiles(dest, "*.parcial", SearchOption.AllDirectories).Any(), n.ToString());
            ok("imagens: presentes depois de baixar", ImageDownload.Present(dest) && !ImageDownload.Present(Path.Combine(dir, "nada")), "");

            // imagens.zip of the release: fones/ and logos/ at the root
            string zip2 = Path.Combine(dir, "imagens.zip"), dest2 = Path.Combine(dir, "imagens2");
            using (var z = System.IO.Compression.ZipFile.Open(zip2, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "fones/g733.png", "logos/chatgpt.png", "logos/../fora.png", "README.md" })
                {
                    using var w = new StreamWriter(z.CreateEntry(name).Open());
                    w.Write("x");
                }
            }
            int n2 = ImageDownload.Unpack(zip2, dest2);
            ok("imagens: zip da release, com fones e logos na raiz", n2 == 2 && File.Exists(Path.Combine(dest2, "fones", "g733.png"))
                && File.Exists(Path.Combine(dest2, "logos", "chatgpt.png")) && !File.Exists(Path.Combine(dest2, "fora.png")), n2.ToString());
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }

        // the real download (ILHA_TESTE_IMAGENS=1, run on a copy of the public build: it writes into its imagens folder)
        if (Environment.GetEnvironmentVariable("ILHA_TESTE_IMAGENS") == "1")
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = System.Threading.Tasks.Task.Run(() => ImageDownload.Download()).Result;
            int fones = Directory.Exists(Path.Combine(ImageDownload.Folder, "fones")) ? Directory.GetFiles(Path.Combine(ImageDownload.Folder, "fones")).Length : 0;
            int logos = Directory.Exists(Path.Combine(ImageDownload.Folder, "logos")) ? Directory.GetFiles(Path.Combine(ImageDownload.Folder, "logos")).Length : 0;
            ok("imagens: download de verdade pelo gh", r.Ok && ImageDownload.Present(),
                $"{r.Message} fones {fones}, logos {logos}, {sw.Elapsed.TotalSeconds:0.0} s, build público {ImageDownload.PublicBuild}");
        }
        else ok("imagens: download de verdade pulado (ILHA_TESTE_IMAGENS)", true, "");
    }

    /// <summary>
    /// 4.7.0: a module never goes off by itself through this window. Until 4.6.0 every save wrote all the boxes as they
    /// were when the window opened, and a module going off left no trace on screen nor in the log.
    /// </summary>
    /// <summary>The AI keys moved here from the chat (4.8.0): the same credentials, and a key that never comes back to the screen.</summary>
    private static void TestAiKeys(Action<string, bool, string> ok)
    {
        const string key = "sk-proj-0123456789abcdefghij", other = "sk-ant-0123456789abcdefghij";
        ok("ai keys: they stay under the names the chat used", IA.ClienteIA.NomeDaCredencial("openai") == "openai" && IA.ClienteIA.NomeDaCredencial("claude") == "anthropic", "");
        ok("ai keys: half a key, or two, is not a key", AiKeys.Clean("  " + key + "\n") == key && AiKeys.Clean("sk-123") == null && AiKeys.Clean(key + " " + key) == null, "");

        // the real Credential Manager, under a name that belongs to nobody
        string own = "teste-" + Guid.NewGuid().ToString("N")[..8] + "-";
        var real = AiKeys.InCredentialManager(own);
        try
        {
            bool before = real.Stored("claude"), wrote = real.Store("claude", other), after = real.Stored("claude");
            ok("ai keys: stored where the translator reads", !before && wrote && after && Credenciais.Ler(own + "anthropic") == other && !real.Stored("openai"), $"{before} {wrote} {after}");
            real.Remove("claude");
            ok("ai keys: removed for good", !real.Stored("claude"), "");
        }
        finally { real.Remove("claude"); real.Remove("openai"); }

        var kept = new Dictionary<string, string> { ["openai"] = key };
        var tested = new List<string>();
        var keys = AiKeys.InMemory(kept, (side, _) => { tested.Add(side); return System.Threading.Tasks.Task.FromResult((side == "openai", side == "openai" ? "Chave válida." : "A Anthropic recusou a chave (401).")); });
        var modules = new List<(string id, string nome, Type? tipoConfig, bool ligado)> { ("a", "Alfa", null, true) };
        int saves = 0;
        using var j = JanelaDeConfiguracoes.ParaTeste(() => new Config(), modules, null, _ => saves++, keys: keys);
        var (o, a) = (j.KeyOnScreen("openai"), j.KeyOnScreen("claude"));
        ok("ai keys: the window says which one there is, and never the key", o.State == "Chave salva" && o.CanTest && o.CanRemove && a.State == "Nenhuma chave salva" && !a.CanTest && !a.CanRemove
            && !(o.State + o.Result + o.Typed).Contains("sk-"), $"{o} {a}");
        j.PasteKey("claude", "sk-ant-metade");
        j.PressSaveKey("claude");
        a = j.KeyOnScreen("claude");
        ok("ai keys: something that is not a key is refused and stays in the box", a.Error && a.Typed == "sk-ant-metade" && !kept.ContainsKey("claude") && j.KeyTyped, a.ToString());
        j.PasteKey("claude", " " + other + " ");
        j.PressSaveKey("claude");
        a = j.KeyOnScreen("claude");
        ok("ai keys: saved, the box is emptied, the key is tested and a refusal is said", kept["claude"] == other && a.Typed == "" && a.State == "Chave salva" && a.Error && a.Result.Contains("401") && tested.SequenceEqual(new[] { "claude" }) && !j.KeyTyped, a.ToString());
        j.PressRemoveKey("openai");
        bool once = kept.ContainsKey("openai");
        j.ForgetRemoveClick("openai");
        j.PressRemoveKey("openai");
        bool late = kept.ContainsKey("openai");
        j.PressRemoveKey("openai");
        ok("ai keys: only a second click soon after the first removes", once && late && !kept.ContainsKey("openai") && j.KeyOnScreen("openai").State == "Nenhuma chave salva", $"{once} {late}");
        j.PasteKey("openai", key);
        j.Salvar();
        ok("ai keys: the window's own Save takes a pasted key along, and not into the config", kept["openai"] == key && saves == 1 && !j.KeyTyped && !JsonSerializer.Serialize(j.Coletar(), Config.Json).Contains("sk-"), $"{saves}");
    }

    /// <summary>What an island from before 4.8.0 loses (the chat) and what it keeps (everything the translator uses).</summary>
    private static void TestRetiredChat(Action<string, bool, string> ok)
    {
        string dir = Path.Combine(Path.GetTempPath(), "ilha-chat-teste-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Config Opened(string name, string? json)
            {
                string file = Path.Combine(dir, name);
                if (json != null) File.WriteAllText(file, json);
                Config.Carregar(file);
                // what stayed in the file is what counts
                return JsonSerializer.Deserialize<Config>(File.ReadAllText(file), Config.Json)!;
            }
            var old = Opened("old.json", """
                {"prioridades":["volume","claude","ia","timer"],"menuEscondido":["ia","mascote"],"atalhosModulos":{"ia":{"mods":3,"tecla":74},"tradutor":{"mods":3,"tecla":89}},
                 "modulos":{"ia":{"ligado":true,"modelo":"gpt-6.1-sol","tradutorModelo":"claude-haiku-5-5","limiteGoogle":900}}}
                """);
            ok("retired chat: its place, shortcut and menu entry leave, the others stay", !old.Prioridades.Contains("ia") && old.Prioridades.Contains("timer") && old.AtalhosModulos.Keys.SequenceEqual(new[] { "tradutor" })
                && old.AtalhosModulos["tradutor"].Tecla == 89 && old.MenuEscondido.SequenceEqual(new[] { "mascote" }), string.Join(",", old.Prioridades));
            var section = old.Modulos["ia"]!;
            ok("retired chat: the translator keeps what was saved for it", section["ligado"]!.GetValue<bool>() && section["tradutorModelo"]!.GetValue<string>() == "claude-haiku-5-5" && section["limiteGoogle"]!.GetValue<int>() == 900, section.ToJsonString());
            ok("retired chat: who had it gets the notice", old.ShowOrlaNotice == true, $"{old.ShowOrlaNotice}");
            old.ShowOrlaNotice = false;
            var again = Opened("again.json", JsonSerializer.Serialize(old, Config.Json));
            ok("retired chat: a notice already seen never comes back", again.ShowOrlaNotice == false && !again.RetireChat(), $"{again.ShowOrlaNotice}");
            ok("retired chat: a new island has nothing to be told", Opened("new.json", null).ShowOrlaNotice == false, "");
            ok("retired chat: an unreadable config gets no notice", Config.Carregar(Broken(dir)).ShowOrlaNotice == false, "");

            string programs = Path.Combine(dir, "Orla");
            bool none = OrlaNotice.IsHere(programs, lookAtProcesses: false);
            Directory.CreateDirectory(Path.Combine(programs, "1.0.0"));
            bool empty = OrlaNotice.IsHere(programs, lookAtProcesses: false);
            File.WriteAllText(Path.Combine(programs, "1.0.0", "Orla.exe"), "");
            ok("retired chat: Orla is found in the folder of its version", !none && !empty && OrlaNotice.IsHere(programs, lookAtProcesses: false), $"{none} {empty}");
        }
        finally { Directory.Delete(dir, true); }

        static string Broken(string dir)
        {
            string file = Path.Combine(dir, "broken.json");
            File.WriteAllText(file, "{\"prioridades\": [\"ia\"");
            return file;
        }
    }

    private static void TestSwitches(Action<string, bool, string> ok)
    {
        static Config With(bool a, bool b)
        {
            var c = new Config();
            c.Modulos["a"] = new JsonObject { ["ligado"] = a, ["vezes"] = 3 };
            c.Modulos["b"] = new JsonObject { ["ligado"] = b };
            return c;
        }
        static string Of(Config? c) => string.Join(" ", new[] { "a", "b", "new" }.Select(id => id + "=" + (c?.Modulos[id]?["ligado"]?.ToJsonString() ?? "?")));
        var modules = new List<(string id, string nome, Type? tipoConfig, bool ligado)>
        {
            ("a", "Alfa", typeof(ConfigDeTeste), true), ("b", "Beta", null, false), ("new", "Novo", null, true),
        };

        var live = With(true, false);
        Config? saved = null;
        // like the core: the file is written now and the config object only changes when it is read again
        using (var j = JanelaDeConfiguracoes.ParaTeste(() => live, modules, null, c => saved = c))
        {
            CheckBox Box(string id) => j.ModulosNaTela.First(m => m.Id == id).Ligado;

            live = With(false, true);
            j.CampoTamanho.Value = 1.1m;
            j.Salvar();
            ok("modules: saving something else turns nothing on or off when the config changed with the window open", Of(saved) == "a=false b=true new=true", Of(saved));
            ok("modules: after a save the boxes show what the config has", !Box("a").Checked && Box("b").Checked && !j.Dirty && j.StatusText == "Salvo. A ilha já está usando.", j.StatusText);

            live = With(true, true);
            j.SyncSwitches(live);
            ok("modules: an untouched box follows the config and does not count as a change", Box("a").Checked && Box("b").Checked && !j.Dirty && j.SwitchedOff().Count == 0, "");

            Box("a").Checked = false;
            bool dirty = j.Dirty;
            string line = j.LineOf("a"), question = j.CloseQuestion();
            ok("modules: unticking warns on the card and in the closing question, by name", dirty && line.StartsWith("a: vai desligar", StringComparison.Ordinal)
                && question.EndsWith("Isto desliga: Alfa.", StringComparison.Ordinal), line + " | " + question);
            j.Salvar();
            ok("modules: turning off by the box is saved and the notice says which one", Of(saved) == "a=false b=true new=true"
                && j.StatusText.EndsWith("Desligado agora: Alfa.", StringComparison.Ordinal) && j.LineOf("a") == "a", Of(saved) + " | " + j.StatusText);
            j.Salvar();
            ok("modules: a second save before the core reads the file again does not bring the old values back", Of(saved) == "a=false b=true new=true" && !Box("a").Checked, Of(saved));

            live = saved!;
            Box("a").Checked = true;
            string back = j.CloseQuestion();
            j.Salvar();
            ok("modules: turning back on by the box is saved", Of(saved) == "a=true b=true new=true" && !back.Contains("Isto desliga", StringComparison.Ordinal)
                && j.StatusText == "Salvo. A ilha já está usando.", Of(saved) + " | " + j.StatusText);

            // turned off somewhere else while the box here is being turned off and on again: what the box shows is what is written
            live = saved!;
            Box("a").Checked = false;
            live = With(false, true);
            j.SyncSwitches(live);
            Box("a").Checked = true;
            j.Salvar();
            ok("modules: a touched box is saved as it shows, even with the config changing meanwhile", Of(saved)!.StartsWith("a=true", StringComparison.Ordinal), Of(saved));

            live = saved!;
            Box("a").Checked = Box("b").Checked = Box("new").Checked = false;
            Lang.Set("en");
            string english = j.CloseQuestion();
            Lang.Set("pt");
            ok("modules: in English the question also says which ones go off", english.EndsWith("This turns off: Alfa, Beta, Novo.", StringComparison.Ordinal), english);
        }

        var between = JanelaDeConfiguracoes.SwitchesBetween(With(true, false), With(false, false));
        ok("modules: the log gets only the ones that changed", between.Count == 1 && between[0] == ("a", false)
            && JanelaDeConfiguracoes.SwitchesBetween(new Config(), With(true, true)).Count == 0, string.Join(",", between));
    }

    public override string Autoteste()
    {
        var r = new StringBuilder();
        void Conferir(string nome, bool ok, string detalhe = "") =>
            r.AppendLine((ok ? "ok      " : "FALHOU  ") + nome + (detalhe.Length > 0 ? $" ({detalhe})" : ""));

        // the assertions below compare Portuguese UI text: pin the language and put the previous choice back at the end
        var previousLanguage = Lang.Choice;
        Lang.Set("pt");
        try
        {
            TestNewGamesAndImages(Conferir);

            // the main menu's grid
            var (spots, rows) = global::Ilha.Menu.Pack(new[] { (1, 1), (1, 1), (1, 1), (1, 1), (1, 1), (1, 2), (1, 1), (2, 1), (1, 1) });
            Conferir("menu grid (5 columns): blocks to the right first, balls fill around them from the left",
                spots[5] == (4, 0) && spots[7] == (2, 0) && spots[0] == (0, 0) && spots[1] == (1, 0) && spots[2] == (0, 1) && spots[6] == (3, 1)
                && spots[8] == (0, 2) && rows == 3, string.Join(" ", spots));
            var (locked, _) = global::Ilha.Menu.Pack(new[] { (1, 1), (1, 1), (1, 1), (1, 2), (1, 1), (2, 1), (1, 1) });
            Conferir("menu grid: two balls fewer (the lock) leave the blocks where they were",
                locked[3] == spots[5] && locked[5] == spots[7], string.Join(" ", locked));
            var (wide, wideRows) = global::Ilha.Menu.Pack(new[] { (1, 1), (1, 1), (1, 1), (2, 1), (9, 9) });
            Conferir("menu grid: blocks in order at the rightmost spot; oversized is clamped to 5x4",
                wide[3] == (3, 0) && wide[4] == (0, 1) && wide[0] == (0, 0) && wide[2] == (2, 0) && wideRows == 5, string.Join(" ", wide));
            Conferir("menu grid: empty", global::Ilha.Menu.Pack(Array.Empty<(int, int)>()).Rows == 0);

            // formulário por reflexão
            var secao = new JsonObject { ["ligado"] = false, ["vezes"] = 7, ["nome"] = "lido", ["lado"] = 2, ["desconhecida"] = "fica" };
            var inst = (ConfigDeTeste)Formulario.Instanciar(typeof(ConfigDeTeste), secao);
            Conferir("instanciar lê a seção e completa com o padrão", inst.Vezes == 7 && inst.Nome == "lido" && inst.Lado == Lado.Direita && inst.Itens.Count == 2);
            var campos = Formulario.Gerar(typeof(ConfigDeTeste), inst);
            var tipos = string.Join(",", campos.Select(c => c.Editor.GetType().Name));
            Conferir("gera um controle por campo editável, na ordem", tipos == "CheckBox,NumericUpDown,NumericUpDown,TextBox,ComboBox,TextBox", tipos);
            Conferir("dicionário e [JsonIgnore] ficam de fora", Formulario.NaoEditaveis(typeof(ConfigDeTeste)).SequenceEqual(new[] { "mapa" }) && campos.All(c => c.Propriedade.Name != "Escondido"));
            Conferir("rótulos: [DisplayName] e nome separado", campos[3].Rotulo == "Nome bonito" && campos[0].Rotulo == "Ligar" && Formulario.Humanizar("procurarSozinha") == "Procurar sozinha");
            var vezes = (NumericUpDown)campos[1].Editor;
            Conferir("[Range] vira o limite do campo numérico", vezes.Minimum == 1 && vezes.Maximum == 10 && vezes.Value == 7);
            Conferir("descrição vem do [Description]", campos[5].Descricao == "Um por linha");

            ((CheckBox)campos[0].Editor).Checked = false;
            vezes.Value = 9;
            ((NumericUpDown)campos[2].Editor).Value = 1.5m;
            ((TextBox)campos[3].Editor).Text = "novo";
            ((ComboBox)campos[4].Editor).SelectedItem = "Esquerda";
            ((TextBox)campos[5].Editor).Text = "um\r\n\r\n  dois  \r\ntrês";
            Formulario.Aplicar(campos, inst);
            Conferir("os controles voltam para a instância", !inst.Ligar && inst.Vezes == 9 && Math.Abs(inst.Fator - 1.5) < 1e-9 && inst.Nome == "novo"
                && inst.Lado == Lado.Esquerda && inst.Itens.SequenceEqual(new[] { "um", "dois", "três" }), string.Join("|", inst.Itens));
            var mesclada = Formulario.Mesclar(secao, typeof(ConfigDeTeste), inst, true);
            Conferir("mesclar mantém chave desconhecida, troca o ligado e grava os campos",
                mesclada["desconhecida"]?.GetValue<string>() == "fica" && mesclada["ligado"]?.GetValue<bool>() == true
                && mesclada["vezes"]?.GetValue<int>() == 9 && mesclada["mapa"]?["k"]?.GetValue<int>() == 1, mesclada.ToJsonString());
            Conferir("mesclar não mexe na seção original", secao["vezes"]?.GetValue<int>() == 7);
            var volta = (ConfigDeTeste)Formulario.Instanciar(typeof(ConfigDeTeste), mesclada);
            Conferir("a seção mesclada lê de volta igual", volta.Vezes == 9 && volta.Lado == Lado.Esquerda && volta.Itens.Count == 3);
            foreach (var c in campos) c.Editor.Dispose();

            // [Label]/[Help] win over [DisplayName]/[Description] and follow the language
            var labelPt = Formulario.Gerar(typeof(LanguageTestConfig), new LanguageTestConfig());
            Lang.Set("en");
            var labelEn = Formulario.Gerar(typeof(LanguageTestConfig), new LanguageTestConfig());
            Lang.Set("pt");
            Conferir("[Label] e [Help] ganham do [DisplayName] e do [Description] e seguem o idioma",
                labelPt[0].Rotulo == "Rótulo em português" && labelPt[0].Descricao == "Ajuda em português" && labelPt[0].Editor.Text == "Rótulo em português"
                && labelEn[0].Rotulo == "English label" && labelEn[0].Descricao == "English help" && labelEn[0].Editor.Text == "English label",
                $"{labelPt[0].Rotulo} | {labelPt[0].Descricao} | {labelEn[0].Rotulo} | {labelEn[0].Descricao}");
            foreach (var c in labelPt.Concat(labelEn)) c.Editor.Dispose();

            // seção que não lê não vira o padrão (salvar o padrão apagaria o que estava escrito à mão)
            var ruim = new JsonObject { ["ligado"] = false, ["vezes"] = "7", ["itens"] = new JsonArray("manual") };
            bool recusou = false;
            try { Formulario.Instanciar(typeof(ConfigDeTeste), ruim); } catch (InvalidOperationException) { recusou = true; }
            Conferir("seção ilegível dá erro em vez do padrão", recusou);
            var ruimMesclada = Formulario.Mesclar(ruim, null, null, true);
            ruim["ligado"] = true;
            Conferir("mesclar sem tipo mantém a seção e só troca o ligado", JsonNode.DeepEquals(ruimMesclada, ruim), ruimMesclada.ToJsonString());
            ruim["ligado"] = false;

            // só o que a pessoa mexeu vai por cima da instância
            var base0 = new ConfigDeTeste();
            var cs = Formulario.Gerar(typeof(ConfigDeTeste), base0);
            var iniciais = Formulario.Valores(cs);
            ((NumericUpDown)cs[1].Editor).Value = 8;
            var maisNova = new ConfigDeTeste { Nome = "do módulo", Vezes = 5 };
            Formulario.AplicarMudados(cs, iniciais, maisNova);
            Conferir("aplicar só os mudados: o mexido vai, o resto fica o da instância", maisNova.Vezes == 8 && maisNova.Nome == "do módulo", $"{maisNova.Vezes} {maisNova.Nome}");
            foreach (var c in cs) c.Editor.Dispose();

            // captura de atalho
            var (r1, a1) = CaixaDeAtalho.DeTecla(Keys.Space, true, true, false, false);
            Conferir("Ctrl + Alt + Espaço", r1 == CaixaDeAtalho.Resultado.Atalho && a1.Mods == (Nativo.MOD_CONTROL | Nativo.MOD_ALT) && a1.Tecla == 0x20, Teclas.Nome(a1));
            var (r2, a2) = CaixaDeAtalho.DeTecla(Keys.K, false, false, true, true);
            Conferir("Shift + Win + K", r2 == CaixaDeAtalho.Resultado.Atalho && a2.Mods == (Nativo.MOD_SHIFT | Nativo.MOD_WIN) && a2.Tecla == (int)Keys.K, Teclas.Nome(a2));
            Conferir("só o modificador espera a tecla", CaixaDeAtalho.DeTecla(Keys.ControlKey, true, false, false, false).Resultado == CaixaDeAtalho.Resultado.Ignorar);
            Conferir("letra sozinha é recusada", CaixaDeAtalho.DeTecla(Keys.A, false, false, false, false).Resultado == CaixaDeAtalho.Resultado.SemModificador);
            Conferir("F9 sozinho vale", CaixaDeAtalho.DeTecla(Keys.F9, false, false, false, false) is { Resultado: CaixaDeAtalho.Resultado.Atalho, Atalho.Tecla: (int)Keys.F9 });
            var (r3, a3) = CaixaDeAtalho.DeTecla(Keys.Back, false, false, false, false);
            Conferir("Backspace deixa sem atalho", r3 == CaixaDeAtalho.Resultado.Atalho && a3.Tecla == 0 && Teclas.Nome(a3) == "nenhum");
            Conferir("Esc desfaz", CaixaDeAtalho.DeTecla(Keys.Escape, false, false, false, false).Resultado == CaixaDeAtalho.Resultado.Cancelar);

            // Esc fecha a janela, menos na caixa de atalho (lá ele desfaz)
            using (var caixa = new CaixaDeAtalho())
            using (var campo = new TextBox())
                Conferir("Esc fecha a janela fora da caixa de atalho",
                    JanelaDeConfiguracoes.EscFecha(null) && JanelaDeConfiguracoes.EscFecha(campo) && !JanelaDeConfiguracoes.EscFecha(caixa));

            // prioridades
            var l = new List<string> { "a", "b", "c" };
            Conferir("subir e descer", JanelaDeConfiguracoes.Mover(l, 2, -1) && l.SequenceEqual(new[] { "a", "c", "b" }) && !JanelaDeConfiguracoes.Mover(l, 0, -1) && !JanelaDeConfiguracoes.Mover(l, 2, 1));

            // módulos de verdade, sem rodar o construtor deles
            var cfg = new Config();
            cfg.Modulos["atualizador"] = new JsonObject { ["ligado"] = false };
            var mods = JanelaDeConfiguracoes.ModulosDaConfig(cfg);
            var atu = mods.FirstOrDefault(m => m.id == "atualizador");
            Conferir("lista de módulos acha o atualizador com a config dele e o ligado da config",
                atu.tipoConfig?.Name == "ConfigAtualizador" && !atu.ligado && mods.Any(m => m.id == "configuracoes" && m.ligado), string.Join(",", mods.Select(m => m.id)));

            // a janela inteira, sem mostrar
            cfg.AtalhosModulos["timer"] = new Atalho { Mods = Nativo.MOD_CONTROL, Tecla = (int)Keys.T };
            cfg.Modulos["teste"] = new JsonObject { ["ligado"] = true, ["vezes"] = 4, ["outra"] = 1 };
            cfg.Modulos["ilegivel"] = new JsonObject { ["ligado"] = true, ["vezes"] = "7", ["itens"] = new JsonArray("manual") };
            var antes = JsonSerializer.Serialize(cfg, Config.Json);
            var lista = mods.Select(m => (m.id, m.nome, m.tipoConfig, m.ligado)).ToList();
            lista.Add(("teste", "Teste", typeof(ConfigDeTeste), true));
            lista.Add(("ilegivel", "Ilegível", typeof(ConfigDeTeste), true));
            var padroes = new Dictionary<string, Atalho> { ["calculadora"] = new() { Mods = Nativo.MOD_CONTROL | Nativo.MOD_ALT, Tecla = (int)Keys.C }, ["timer"] = new() { Mods = Nativo.MOD_ALT, Tecla = (int)Keys.T } };
            using (var j = JanelaDeConfiguracoes.ParaTeste(() => cfg, lista, padroes))
            {
                Conferir("janela monta sem mostrar", !j.Visible && j.ModulosNaTela.Count() == lista.Count);
                Conferir("aba de módulos tem os campos do de teste", j.ModulosNaTela.First(m => m.Id == "teste").Campos.Count == 6);
                Conferir("aba de atalhos junta os registrados e os da config", j.CaixasDeAtalho.Select(a => a.Nome).SequenceEqual(new[] { "calculadora", "timer" }, StringComparer.OrdinalIgnoreCase));
                var sem = j.Coletar();
                // o que a tela representa sem mexer em nada: a mesma config, mais as seções dos módulos que ainda não tinham
                var semNode = JsonSerializer.SerializeToNode(sem, Config.Json)!.AsObject();
                var antesNode = JsonNode.Parse(antes)!.AsObject();
                semNode.Remove("modulos");
                antesNode.Remove("modulos");
                Conferir("sem mexer, coletar devolve a mesma config", semNode.ToJsonString() == antesNode.ToJsonString());
                Conferir("sem mexer, o atalho trocado continua trocado e o padrão não é gravado",
                    sem.AtalhosModulos.ContainsKey("timer") && !sem.AtalhosModulos.ContainsKey("calculadora"));
                Conferir("sem mexer, a seção do teste mantém chave desconhecida", sem.Modulos["teste"]?["outra"]?.GetValue<int>() == 1 && sem.Modulos["teste"]?["vezes"]?.GetValue<int>() == 4);
                Conferir("sem mexer, o atualizador continua desligado", sem.Modulos["atualizador"]?["ligado"]?.GetValue<bool>() == false);
                Conferir("foco: a seção mostra os modos de fábrica e grava de volta", j.ListaDoFoco.Items.Count == 4 && sem.Modulos["foco"]?["modos"] is JsonArray fm && fm.Count == 4);
                j.NovoModoDoFoco();
                j.CampoNomeDoFoco.Text = "Leitura";
                var comFoco = j.Coletar();
                var modos = comFoco.Modulos["foco"]?["modos"]?.Deserialize<List<global::Ilha.Focus.FocusMode>>(Config.Json);
                Conferir("foco: modo novo com o nome digitado vai para o salvar", modos?.Count == 5 && modos[4].Nome == "Leitura" && j.ListaDoFoco.Items[4] as string == "Leitura",
                    string.Join(",", modos?.Select(m => m.Nome) ?? Array.Empty<string>()));
                Conferir("seção ilegível fica sem campos e sai do salvar intacta",
                    j.ModulosNaTela.First(m => m.Id == "ilegivel").Campos.Count == 0 && JsonNode.DeepEquals(sem.Modulos["ilegivel"], cfg.Modulos["ilegivel"]),
                    sem.Modulos["ilegivel"]?.ToJsonString() ?? "null");

                j.CampoTamanho.Value = 1.25m;
                j.CampoColada.Checked = true;
                Mover(j.ListaDePrioridades, 1);
                j.ListaDeJogos.Items.Add("jogo-novo.exe");
                j.ModulosNaTela.First(m => m.Id == "atualizador").Ligado.Checked = true;
                j.CaixasDeAtalho.First(a => a.Nome == "timer").Caixa.Valor = padroes["timer"];
                Conferir("opções novas abrem com o valor da config",
                    j.CampoAtrasoRecolher.Value == cfg.AtrasoRecolherMs && j.CampoBorda.Checked == cfg.BordaAdaptativa && j.CampoRelogio.Checked == cfg.Relogio
                    && j.CampoAtrasoRecolher.Minimum == 0 && j.CampoAtrasoRecolher.Maximum == 5000);
                j.CampoAtrasoRecolher.Value = 1200;
                j.CampoBorda.Checked = !cfg.BordaAdaptativa;
                j.CampoRelogio.Checked = !cfg.Relogio;
                Conferir("idioma abre no da config", j.CampoIdioma.SelectedIndex == JanelaDeConfiguracoes.LanguageIndex(cfg.Language) && cfg.Language == "auto");
                j.CampoIdioma.SelectedIndex = 2;
                var com = j.Coletar();
                Conferir("mexendo, coletar leva o idioma", com.Language == "en" && cfg.Language == "auto", com.Language);
                Conferir("mexendo, coletar leva o atraso de recolher, a borda e a hora",
                    com.AtrasoRecolherMs == 1200 && com.BordaAdaptativa != cfg.BordaAdaptativa && com.Relogio != cfg.Relogio,
                    $"{com.AtrasoRecolherMs} {com.BordaAdaptativa} {com.Relogio}");
                Conferir("mexendo, coletar leva tamanho, colada, prioridade, jogo e módulo",
                    Math.Abs(com.Tamanho - 1.25f) < 1e-5 && com.Colada && com.Prioridades[0] == cfg.Prioridades[1]
                    && com.JogosCompetitivos.Last() == "jogo-novo.exe" && com.Modulos["atualizador"]?["ligado"]?.GetValue<bool>() == true);
                Conferir("atalho de volta ao padrão sai da config", !com.AtalhosModulos.ContainsKey("timer"));
                Conferir("coletar não mexe na config que vale", cfg.Tamanho == 1f && !cfg.Colada && cfg.AtalhosModulos.ContainsKey("timer"));

                // o módulo grava a seção dele com a tela aberta (estado do timer, por exemplo): salvar não volta ela
                cfg.Modulos["teste"] = new JsonObject { ["ligado"] = true, ["vezes"] = 4, ["outra"] = 1, ["nome"] = "do módulo", ["mapa"] = new JsonObject { ["k"] = 5 } };
                ((NumericUpDown)j.ModulosNaTela.First(m => m.Id == "teste").Campos[2].Editor).Value = 2m;
                var depois = j.Coletar().Modulos["teste"];
                Conferir("salvar parte da seção de agora e só põe por cima o que a tela mudou",
                    depois?["mapa"]?["k"]?.GetValue<int>() == 5 && depois?["nome"]?.GetValue<string>() == "do módulo"
                    && depois?["fator"]?.GetValue<double>() == 2.0 && depois?["vezes"]?.GetValue<int>() == 4 && depois?["outra"]?.GetValue<int>() == 1,
                    depois?.ToJsonString() ?? "null");
            }

            // a janela fica aberta depois do salvar: mudar, salvar, desfazer e salvar de novo também grava a volta
            var cfgSalva = new Config();
            cfgSalva.Modulos["teste"] = new JsonObject { ["ligado"] = true, ["vezes"] = 3 };
            cfgSalva.Modulos["lista"] = new JsonArray("manual");
            var listaSalvar = new List<(string id, string nome, Type? tipoConfig, bool ligado)>
            {
                ("teste", "Teste", typeof(ConfigDeTeste), true),
                ("lista", "Lista", typeof(ConfigDeTeste), true),
            };
            using (var j = JanelaDeConfiguracoes.ParaTeste(() => cfgSalva, listaSalvar, null, c => cfgSalva = c))
            {
                var vz = (NumericUpDown)j.ModulosNaTela.First(m => m.Id == "teste").Campos[1].Editor;
                vz.Value = 5;
                j.Salvar();
                var primeiro = cfgSalva.Modulos["teste"]?["vezes"]?.GetValue<int>();
                vz.Value = 3;
                j.Salvar();
                var segundo = cfgSalva.Modulos["teste"]?["vezes"]?.GetValue<int>();
                Conferir("salvar, desfazer e salvar de novo grava a volta", primeiro == 5 && segundo == 3, $"{primeiro} {segundo}");

                var lst = j.ModulosNaTela.First(m => m.Id == "lista");
                Conferir("seção que não é objeto fica sem campos, com o ligado travado, e sai do salvar intacta",
                    lst.Campos.Count == 0 && !lst.Ligado.Enabled && JsonNode.DeepEquals(cfgSalva.Modulos["lista"], new JsonArray("manual")),
                    cfgSalva.Modulos["lista"]?.ToJsonString() ?? "null");
            }
            TestSwitches(Conferir);
            TestAiKeys(Conferir);
            TestRetiredChat(Conferir);

            // in English: window title, module names (ModuloAttribute.English) and shortcut names follow the language
            Lang.Set("en");
            var modsEn = JanelaDeConfiguracoes.ModulosDaConfig(new Config());
            // the Menu section: a box per entry; an entry hidden before but not listed now (module off) stays hidden
            var cfgMenu = new Config { MenuEscondido = new List<string> { "mascote", "velho" } };
            using (var j = JanelaDeConfiguracoes.ParaTeste(() => cfgMenu, lista, null, null, new[] { ("conversas", "Conversas"), ("mascote", "Mascote") }))
            {
                var caixas = j.MenuNaTela.ToList();
                bool marcadas = caixas.Count == 2 && caixas[0].Mostrar.Checked && !caixas[1].Mostrar.Checked;
                caixas[0].Mostrar.Checked = false;
                caixas[1].Mostrar.Checked = true;
                var escondidos = j.Coletar().MenuEscondido;
                Conferir("menu section: boxes from the config, hiding and showing, unlisted hidden ids kept",
                    marcadas && escondidos.OrderBy(x => x).SequenceEqual(new[] { "conversas", "velho" }), string.Join(",", escondidos));
            }
            var menuTeste = new MenuDaIlha();
            menuTeste.Adicionar(new ItemDoMenu { Id = "a", Nome = "A", Abrir = () => { } });
            menuTeste.Adicionar(new ItemDoMenu { Id = "b", Nome = "B", Abrir = () => { } });
            menuTeste.Esconder(new[] { "B" });
            Conferir("hidden menu entries leave the menu only (case does not matter)", menuTeste.Visiveis.Select(i => i.Id).SequenceEqual(new[] { "a" }) && menuTeste.Itens.Count == 2);

            using (var j = JanelaDeConfiguracoes.ParaTeste(() => new Config(), modsEn, null))
                Conferir("em inglês, a janela e os nomes dos módulos e dos atalhos saem em inglês",
                    j.Text == "Ilha settings" && modsEn.Any(m => m.id == "configuracoes" && m.nome == "Settings window")
                    && JanelaDeConfiguracoes.NomeDoAtalho("calculadora") == "Calculator" && Teclas.Nome(new Atalho { Mods = 0, Tecla = 0 }) == "none",
                    j.Text);
            Lang.Set("pt");
            Conferir("em português, os mesmos nomes voltam",
                JanelaDeConfiguracoes.ModulosDaConfig(new Config()).Any(m => m.id == "configuracoes" && m.nome == "Tela de configurações")
                && JanelaDeConfiguracoes.NomeDoAtalho("calculadora") == "Calculadora" && JanelaDeConfiguracoes.LanguageIndex("EN") == 2 && JanelaDeConfiguracoes.LanguageIndex("xx") == 0);

            // opcional, para o desenvolvimento: ILHA_FOTO_CONFIG=<pasta> guarda uma foto de cada aba (sem mostrar a janela)
            var pastaFotos = Environment.GetEnvironmentVariable("ILHA_FOTO_CONFIG");
            if (!string.IsNullOrEmpty(pastaFotos))
            {
                // one key stored and one not, so the picture shows both cards
                using var j = JanelaDeConfiguracoes.ParaTeste(() => cfg, lista, padroes, keys: AiKeys.InMemory(new() { ["openai"] = "x" },
                    (_, _) => System.Threading.Tasks.Task.FromResult((true, "Chave válida: 87 modelo(s) nesta conta."))));
                j.PressTestKey("openai");
                var fotos = j.Fotografar(pastaFotos);
                r.AppendLine($"info    {fotos.Count} fotos das abas em {pastaFotos}");
            }
        }
        catch (Exception e) { Conferir("testes da tela", false, e.ToString()); }
        finally { Lang.Set(previousLanguage); }
        return r.ToString().TrimEnd();
    }

    private static void Mover(List<string> l, int i) => JanelaDeConfiguracoes.Mover(l, i, -1);
}
