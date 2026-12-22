using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Ilha.Claude;

/// <summary>`Ilha.exe --testar claude`: a lógica pura do módulo, o protocolo do pipe de ponta a ponta e sondas só de leitura.</summary>
internal static class AutotesteClaude
{
    private static readonly StringBuilder R = new();

    private static void Ok(bool cond, string o)
    {
        R.AppendLine((cond ? "ok      " : "FALHOU  ") + o);
    }

    private static void Info(string o) => R.AppendLine("ok      " + o);

    public static string Rodar()
    {
        R.Clear();
        // the texts below are asserted in Portuguese: pin the language and give back the choice at the end
        string idioma = Lang.Choice;
        Lang.Set("pt");
        try { RodarTudo(); }
        finally { Lang.Set(idioma); }
        return R.ToString().TrimEnd();
    }

    private static void RodarTudo()
    {
        Bloco("parser de eventos", Parser);
        Bloco("leitor da fila", Leitor);
        Bloco("vigia da fila (arquivo de verdade)", VigiaDeVerdade);
        Bloco("texto neutro", TextoNeutro);
        Bloco("máquina de estados", Maquina);
        Bloco("permissão na máquina", PermissaoNaMaquina);
        Bloco("session files alone", FilesAlone);
        Bloco("waiting, from the files", Waiting);
        Bloco("sources and models", SourcesAndModels);
        Bloco("folder watcher that outlives the folder", Steady);
        Bloco("session folder (real files)", SessionFolder);
        Bloco("arquivo de sessão", ArquivoSessao);
        Bloco("botão do modelo", Botao);
        Bloco("app of December 2026", AppOfDecember2026);
        Bloco("look", Look);
        Bloco("protocolo do pipe", Protocolo);
        Bloco("pipe de ponta a ponta", PipeDePontaAPonta);
        Bloco("hook em python", HookPython);
        Bloco("sonda: arquivos de sessão", SondaSessoes);
        Bloco("sonda: app do Claude", SondaApp);
        Bloco("textos em inglês", EmIngles);
    }

    private static void EmIngles()
    {
        Lang.Set("en");
        try
        {
            Ok(Neutro.DoEvento(Ev(1, "ouvindo")) == "Thinking", "en: ouvindo vira Thinking");
            Ok(Neutro.DoEvento(Ev(1, "digitando", detalhe: "Editando Demo.cs", ligada: true)) == "Editing Demo.cs", "en: o verbo do hook é traduzido, o arquivo fica");
            Ok(Neutro.DoEvento(Ev(1, "rodando", detalhe: "descrição na voz dela", ligada: true)) == "Running a command", "en: comando com persona vira Running a command");
            Ok(BotaoDoModelo.Rotulos.Length == 5 && BotaoDoModelo.Rotulos[1] == "Medium" && BotaoDoModelo.Rotulos[4] == "Max", "en: os 5 rótulos de esforço em inglês (Ultracode fica fora, é um interruptor)");
            Ok(BotaoDoModelo.Ler("Modelo: Sonnet 5.5 Médio").Nivel == 1, "en: o botão do app em português continua sendo lido");
            Ok(BotaoDoModelo.Rotulo(2, true) == "High · Ultracode" && BotaoDoModelo.Rotulo(0, false) == "Low", "en: o chip mostra High · Ultracode");
            var m = new Sessoes();
            m.Aplicar(Ev(100, "ouvindo"), false);
            Ok(m.Pegar("s")!.Texto == "Thinking", "en: a máquina escreve Thinking");
        }
        finally { Lang.Set("pt"); }
    }

    private static void Bloco(string nome, Action a)
    {
        try { a(); }
        catch (Exception e) { R.AppendLine($"FALHOU  {nome}: exceção {e.GetType().Name}: {e.Message}"); }
    }

    // ------------------------------------------------------------------ lógica pura

    private const string L1 = "{\"t\": 1793550000.125, \"tipo\": \"ouvindo\", \"sessao\": \"s-1\", \"projeto\": \"ilha\", \"ligada\": false, \"limpa\": true, \"facetas\": [], \"volume\": null, \"emoji\": null, \"teto\": false}";
    private const string L2 = "{\"t\": 1793550003.5, \"tipo\": \"digitando\", \"sessao\": \"s-1\", \"projeto\": \"ilha\", \"ligada\": false, \"limpa\": true, \"detalhe\": \"Editando Ilha.cs\"}";
    private const string L3 = "{\"t\": 1793550010.0, \"tipo\": \"rodando\", \"sessao\": \"s-1\", \"projeto\": \"ilha\", \"ligada\": true, \"limpa\": false, \"detalhe\": \"texto de outra voz que nunca aparece\"}";
    private const string L4 = "{\"t\": 1793550020.0, \"tipo\": \"terminou\", \"sessao\": \"s-1\", \"projeto\": \"ilha\", \"ligada\": false, \"limpa\": true, \"pergunta\": false, \"fala\": \"resposta inteira que nunca aparece\", \"duracao\": 20}";
    private const string L5 = "{\"t\": 1793550030.0, \"tipo\": \"fala\", \"sessao\": \"s-2\", \"projeto\": \"açaí\", \"ligada\": true, \"texto\": \"segredo\"}";

    private static void Parser()
    {
        var e = Evento.Ler(L2)!;
        Ok(e != null && e.T == 1793550003.5 && e.Tipo == "digitando" && e.Sessao == "s-1" && e.Projeto == "ilha" && e.Detalhe == "Editando Ilha.cs", "linha de ferramenta lida com hora, tipo, sessão, projeto e detalhe");
        var t = Evento.Ler(L4)!;
        Ok(t.Duracao == 20 && !t.Pergunta && !t.Ligada, "terminou com duração e sem pergunta");
        var f = Evento.Ler(L5)!;
        Ok(f.Projeto == "açaí" && f.Ligada && f.Detalhe == "", "acento no projeto e o texto da fala nunca é guardado");
        Ok(Evento.Ler("") == null && Evento.Ler("{quebrado") == null && Evento.Ler("[1,2]") == null, "linha vazia, JSON quebrado e não objeto viram null");
        Ok(Evento.Ler("{\"tipo\":\"ouvindo\"}") == null && Evento.Ler("{\"t\":5}") == null, "sem hora ou sem tipo não é evento");
        Ok(Evento.Ler("{\"t\":7,\"tipo\":\"notificacao\",\"sessao\":\"x\",\"aviso\":\"permission_prompt\",\"titulo\":\"t\",\"texto\":\"u\"}")!.Aviso == "permission_prompt", "aviso da notificação");
        Ok(Evento.Ler("{\"t\":8,\"tipo\":\"rodando\",\"sessao\":\"x\",\"detalhe\":\"ab\\ud83d\"}") is { Tipo: "rodando", Sessao: "x", Detalhe: "" }, "a text cut in the middle of an emoji: only that text is lost");
    }

    private static MemoryStream Fluxo(string texto) { var m = new MemoryStream(); var b = Encoding.UTF8.GetBytes(texto); m.Write(b); return m; }

    private static void Leitor()
    {
        var l = new LeitorDeFila();
        var m = Fluxo(L1 + "\n" + L2 + "\n" + L3.Substring(0, 30));
        var a = l.Ler(m);
        Ok(a.Count == 2 && a[0].Tipo == "ouvindo" && a[1].Tipo == "digitando", "lê as linhas inteiras e deixa a linha pela metade");
        long pos = l.Posicao;
        m.Write(Encoding.UTF8.GetBytes(L3.Substring(30) + "\n"));
        var b = l.Ler(m);
        Ok(b.Count == 1 && b[0].Tipo == "rodando" && l.Posicao > pos, "completa a linha que estava pela metade");
        Ok(l.Ler(m).Count == 0, "nada novo, nada lido");

        // o hook corta o começo: o arquivo encolhe para as últimas linhas e ganha uma nova
        var m2 = Fluxo(L3 + "\n" + L4 + "\n");
        var c = l.Ler(m2);
        Ok(c.Count == 1 && c[0].Tipo == "terminou", "arquivo encolheu: relê do começo e pula o que já tinha saído (pela hora)");

        // trocado pelo os.replace com tamanho maior que a posição: o vigia pede para recomeçar
        var l2 = new LeitorDeFila();
        l2.Ler(Fluxo(L1 + "\n"));
        l2.Recomecar();
        var d = l2.Ler(Fluxo(L1 + "\n" + L2 + "\n" + L4 + "\n" + L5 + "\n"));
        Ok(d.Count == 3 && d[0].Tipo == "digitando", "arquivo trocado: relê e só entrega o que é novo");

        var l3 = new LeitorDeFila();
        var e = l3.Ler(Fluxo(L1 + "\n" + L1 + "\n" + "lixo\n" + L2 + "\r\n"));
        Ok(e.Count == 2, "linha repetida (mesma hora) sai uma vez só; lixo e \\r ignorados");
    }

    private static void VigiaDeVerdade()
    {
        var pasta = Path.Combine(Path.GetTempPath(), "ilha-teste-fila-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(pasta);
        var arq = Path.Combine(pasta, "eventos.jsonl");
        try
        {
            File.WriteAllText(arq, L1 + "\n");
            var recebidos = new List<(string Tipo, bool Primeira)>();
            using var sinal = new SemaphoreSlim(0);
            using (var v = new VigiaDaFila(arq, (evs, primeira) => { lock (recebidos) foreach (var e in evs) recebidos.Add((e.Tipo, primeira)); sinal.Release(); }))
            {
                Ok(sinal.Wait(3000), "leitura inicial chega");
                lock (recebidos) Ok(recebidos.Count == 1 && recebidos[0].Primeira, "a leitura inicial é marcada como histórico");
                // como o hook: abre em append, escreve e fecha
                File.AppendAllText(arq, L2 + "\n");
                Ok(sinal.Wait(3000), "append do hook chega pelo FileSystemWatcher");
                File.AppendAllText(arq, L3 + "\n");
                sinal.Wait(3000);
                lock (recebidos) Ok(recebidos.Count == 3 && !recebidos[1].Primeira && recebidos[2].Tipo == "rodando", "cada append chega uma vez, em ordem");
                // como o os.replace do corte: grava num temporário e troca por cima (falha se a ilha segurar o arquivo)
                var tmp = arq + ".tmp";
                File.WriteAllText(tmp, L3 + "\n" + L4 + "\n");
                bool trocou = false;
                for (int i = 0; i < 10 && !trocou; i++)
                {
                    try { File.Move(tmp, arq, overwrite: true); trocou = true; }
                    catch (IOException) { Thread.Sleep(40); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(40); }
                }
                Ok(trocou, "o arquivo pode ser trocado por cima (a ilha não segura o arquivo aberto)");
                var fim = Environment.TickCount64 + 3000;
                while (Environment.TickCount64 < fim) { lock (recebidos) if (recebidos.Count >= 4) break; Thread.Sleep(30); }
                Thread.Sleep(200);
                lock (recebidos) Ok(recebidos.Count == 4 && recebidos[3].Tipo == "terminou", "depois da troca: só o evento novo, sem repetir o que já tinha saído");
            }
        }
        finally
        {
            try { Directory.Delete(pasta, true); } catch (IOException) { }
        }
    }

    private static Evento Ev(double t, string tipo, string sessao = "s", string detalhe = "", bool ligada = false, string aviso = "", double? dur = null, bool pergunta = false) =>
        new() { T = t, Tipo = tipo, Sessao = sessao, Projeto = "proj-" + sessao, Detalhe = detalhe, Ligada = ligada, Aviso = aviso, Duracao = dur, Pergunta = pergunta };

    private static void TextoNeutro()
    {
        Ok(Neutro.DoEvento(Ev(1, "ouvindo")) == "Pensando", "ouvindo vira Pensando");
        Ok(Neutro.DoEvento(Ev(1, "lendo", detalhe: "Lendo Ilha.cs", ligada: true)) == "Lendo Ilha.cs", "ligada: ler com nome de arquivo continua");
        Ok(Neutro.DoEvento(Ev(1, "digitando", detalhe: "Editando Demo.cs", ligada: true)) == "Editando Demo.cs", "ligada: editar com nome de arquivo continua");
        Ok(Neutro.DoEvento(Ev(1, "digitando", detalhe: "Editando um texto qualquer dela", ligada: true)) == "Editando arquivos", "ligada: detalhe que não é só um arquivo vira genérico");
        Ok(Neutro.DoEvento(Ev(1, "rodando", detalhe: "descrição na voz dela", ligada: true)) == "Rodando um comando", "ligada: comando sempre vira Rodando um comando");
        Ok(Neutro.DoEvento(Ev(1, "rodando", detalhe: "Compila o projeto", ligada: false)) == "Compila o projeto", "sem persona: a descrição do comando aparece");
        Ok(Neutro.DoEvento(Ev(1, "rodando", ligada: false)) == "Rodando um comando", "sem detalhe: Rodando um comando");
        Ok(Neutro.DoEvento(Ev(1, "lendo", detalhe: "Procurando segredo.*", ligada: true)) == "Procurando nos arquivos", "ligada: o padrão da busca não aparece");
        Ok(Neutro.DoEvento(Ev(1, "fala", detalhe: "x", ligada: false)) == "" && Neutro.DoEvento(Ev(1, "balao", detalhe: "x")) == "", "fala e balão nunca viram texto");
        Ok(Neutro.Duracao(45) == "45 s" && Neutro.Duracao(200) == "3 min 20 s" && Neutro.Duracao(120) == "2 min" && Neutro.Duracao(3900) == "1 h 05 min", "duração escrita");
    }

    private static void Maquina()
    {
        var m = new Sessoes();
        Ok(m.Aplicar(Ev(100, "ouvindo"), false).Terminaram.Count == 0, "ouvindo não termina nada");
        var s = m.Pegar("s")!;
        Ok(s.Fase == Fase.Pensando && s.Inicio == 100, "ouvindo: pensando, com a hora do pedido");
        m.Aplicar(Ev(103, "digitando", detalhe: "Editando a.cs"), false);
        Ok(s.Fase == Fase.Trabalhando && s.Texto == "Editando a.cs", "digitando: trabalhando, com o arquivo");
        m.Tique(109.5);
        Ok(s.Fase is Fase.Pensando, "6 s sem evento depois de editar: voltou a pensar");
        m.Aplicar(Ev(110, "rodando", detalhe: "Build"), false);
        m.Tique(200);
        Ok(s.Fase == Fase.Trabalhando, "comando longo continua rodando sem evento");
        var ef = m.Aplicar(Ev(220, "terminou"), false);
        Ok(ef.Terminaram.Count == 1 && Math.Abs(ef.Terminaram[0].Duracao - 120) < 0.01 && s.Fase == Fase.Terminou, "terminou: alerta com a duração calculada pelo pedido (120 s)");
        Ok(m.Principal() == null && !Sessoes.Visivel(s), "terminou: sai da ilha na hora (o fim fica só no alerta)");
        Ok(m.ProximoPrazo() is double pz && Math.Abs(pz - (220 + Sessoes.GUARDA_DO_FIM)) < 0.01, "o próximo prazo é o fim da guarda da fase terminou");
        m.Tique(220 + Sessoes.GUARDA_DO_FIM + 1);
        Ok(m.Pegar("s") == null, "depois da guarda, sem arquivo de sessão: esquecida");

        // a duração que vem no evento manda
        var m2 = new Sessoes();
        m2.Aplicar(Ev(10, "ouvindo"), false);
        Ok(m2.Aplicar(Ev(50, "terminou", dur: 33), false).Terminaram[0].Duracao == 33, "duração do evento tem prioridade");
        // histórico (silencioso): sem alerta
        var m3 = new Sessoes();
        m3.Aplicar(Ev(10, "ouvindo"), true);
        Ok(m3.Aplicar(Ev(20, "terminou"), true).Terminaram.Count == 0, "leitura inicial não alerta");
        // terminou sem pedido em andamento (sessão vista no meio): sem alerta
        var m4 = new Sessoes();
        Ok(m4.Aplicar(Ev(20, "terminou"), false).Terminaram.Count == 0, "terminou sem começo conhecido não alerta");

        // Esc: o status vira idle e o Stop não roda
        var m5 = new Sessoes();
        m5.Aplicar(Ev(100, "ouvindo"), false);
        m5.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "busy", StatusEm = 100.5, Nome = "Minha sessão" }, 101);
        m5.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "idle", StatusEm = 130 }, 130);
        m5.Tique(131);
        Ok(m5.Pegar("s")!.Fase == Fase.Pensando, "idle há 1 s: ainda espera o terminou");
        m5.Tique(133.1);
        Ok(m5.Pegar("s")!.Fase == Fase.Parada && m5.Pegar("s")!.Nome == "Minha sessão", "idle há 3 s sem terminou: parou (Esc ou erro), nome da sessão guardado");
        // terminou chegando logo depois do idle: termina normal
        var m6 = new Sessoes();
        m6.Aplicar(Ev(100, "ouvindo"), false);
        m6.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "idle", StatusEm = 140 }, 140);
        Ok(m6.Aplicar(Ev(140.5, "terminou"), false).Terminaram.Count == 1 && m6.Pegar("s")!.Fase == Fase.Terminou, "idle seguido de terminou: terminou");
        // status busy velho (de antes do terminou) não reabre
        m6.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "busy", StatusEm = 120 }, 141);
        Ok(m6.Pegar("s")!.Fase == Fase.Terminou, "busy anterior ao terminou não reabre a sessão");
        m6.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "busy", StatusEm = 150 }, 150);
        Ok(m6.Pegar("s")!.Fase == Fase.Pensando && m6.Pegar("s")!.Inicio == 150, "busy novo sem evento: começou a trabalhar");
        // waiting
        m6.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "waiting", StatusEm = 160, EsperandoPor = "permission prompt" }, 160);
        Ok(m6.Pegar("s")!.Fase == Fase.Esperando && m6.Pegar("s")!.Texto == "Pedindo permissão", "waiting de permissão: pedindo permissão");

        // várias sessões: a que pede permissão primeiro, depois a mais recente em andamento
        var m7 = new Sessoes();
        m7.Aplicar(Ev(100, "ouvindo", "a"), false);
        m7.Aplicar(Ev(105, "ouvindo", "b"), false);
        Ok(m7.Principal()!.Id == "b", "a mais recente em andamento aparece");
        m7.Aplicar(Ev(107, "terminou", "b"), false);
        Ok(m7.Principal()!.Id == "a" && m7.Ordenadas().Count == 1, "a que terminou some; a em andamento fica");
        m7.Aplicar(Ev(109, "notificacao", "b", aviso: "permission_prompt"), false);
        m7.PedidoChegou(new PedidoPermissao { Sessao = "b", Ferramenta = "Bash", Chegou = 110 });
        Ok(m7.Principal()!.Id == "b" && m7.Ordenadas().Count == 2, "a que pede permissão vem primeiro");
        Ok(m7.Aplicar(Ev(120, "fim", "a"), false).Mudou && m7.Pegar("a") == null, "fim: a sessão sai");
        // sessão esquecida (morreu sem fim e sem arquivo)
        var m8 = new Sessoes();
        m8.Aplicar(Ev(100, "rodando"), false);
        m8.Tique(100 + Sessoes.ESQUECIDO + 1);
        Ok(m8.Principal() == null, "trabalhando 15 min sem sinal nenhum: esquecida");
        // privacidade dentro da máquina
        var m9 = new Sessoes();
        m9.Aplicar(Evento.Ler(L3)!, false);
        m9.Aplicar(Evento.Ler(L5)!, false);
        Ok(m9.Pegar("s-1")!.Texto == "Rodando um comando" && m9.Pegar("s-2")!.Texto == "", "fala e detalhe de sessão ligada não viram texto");
        // notificação de idle depois de terminar não muda nada
        var m10 = new Sessoes();
        m10.Aplicar(Ev(1, "ouvindo"), false);
        m10.Aplicar(Ev(2, "terminou", pergunta: true), false);
        m10.Aplicar(Ev(62, "notificacao", aviso: "idle_prompt"), false);
        Ok(m10.Pegar("s")!.Fase == Fase.Terminou && m10.Pegar("s")!.Texto == "Fez uma pergunta", "terminou com pergunta; o aviso de idle não muda");
        m10.Tique(2 + Sessoes.GUARDA_DO_FIM + 1);
        m10.Aplicar(Ev(200, "notificacao", aviso: "idle_prompt"), false);
        Ok(m10.Principal() == null, "aviso de idle depois da guarda do fim: continua fora da ilha");

        // só trabalhando ou pedindo atenção aparece
        var m11 = new Sessoes();
        m11.Aplicar(Ev(1, "ouvindo"), false);
        Ok(m11.Principal() != null, "pensando: aparece");
        m11.Aplicar(Ev(2, "notificacao", aviso: "elicitation_dialog"), false);
        Ok(m11.Principal()?.Fase == Fase.Esperando, "precisa de você: aparece");
        m11.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "waiting", StatusEm = 3 }, 3);
        Ok(m11.Principal()?.Texto == "Esperando você", "waiting no arquivo (pergunta): aparece esperando");
        m11.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "idle", StatusEm = 10 }, 10);
        m11.Tique(14);
        Ok(m11.Pegar("s")!.Fase == Fase.Parada && m11.Principal() == null, "parou (Esc ou erro): sai da ilha na hora");
        var m12 = new Sessoes();
        m12.Aplicar(Ev(1, "ouvindo"), false);
        m12.Aplicar(Ev(5, "notificacao", aviso: "idle_prompt"), false);
        Ok(m12.Principal()?.Texto == "Esperando você", "aviso de idle com o Stop perdido (ainda trabalhando): esperando você");
        var semConstrutor = (AtividadeClaude)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AtividadeClaude));
        Ok(!semConstrutor.AnunciaChegada, "a atividade não abre o cartão sozinha ao ligar");

        // o relógio nunca fica preso: depois de cada Tique no prazo, o próximo prazo é futuro (ou não existe)
        var mx = new Sessoes();
        mx.Aplicar(Ev(10, "ouvindo", "a"), false);
        mx.Aplicar(Ev(11, "digitando", "a", "Editando a.cs"), false);
        mx.AplicarArquivo(new ArquivoDeSessao { SessaoId = "a", Status = "idle", StatusEm = 12 }, 12);
        mx.Aplicar(Ev(10, "ouvindo", "b"), false);
        mx.PedidoChegou(new PedidoPermissao { Sessao = "b", Ferramenta = "Bash", Chegou = 13 });
        mx.AplicarArquivo(new ArquivoDeSessao { SessaoId = "b", Status = "idle", StatusEm = 14 }, 14);
        mx.Aplicar(Ev(10, "rodando", "c"), false);
        mx.Aplicar(Ev(15, "terminou", "d"), false);
        bool preso = false;
        int passos = 0;
        for (double? px = mx.ProximoPrazo(); px != null && passos < 50; px = mx.ProximoPrazo(), passos++)
        {
            mx.Tique(px.Value);
            if (mx.ProximoPrazo() is double prox && prox <= px.Value) { preso = true; break; }
        }
        Ok(!preso && passos < 50, $"relógio sem laço: {passos} prazos até assentar");
    }

    private static void PermissaoNaMaquina()
    {
        var m = new Sessoes();
        m.Aplicar(Ev(100, "ouvindo"), false);
        // o PreToolUse escreve "rodando" antes do hook de permissão; ele pode ser lido depois que o pedido chega
        var p = new PedidoPermissao { Sessao = "s", Ferramenta = "Bash", Resumo = "git push", Chegou = 105 };
        m.PedidoChegou(p);
        var ef = m.Aplicar(Ev(104.9, "rodando", detalhe: "Push"), false);
        Ok(ef.Encerrados.Count == 0 && m.Pegar("s")!.Pedidos.Count == 1 && m.Pegar("s")!.Fase == Fase.Esperando, "evento anterior ao pedido não fecha o cartão nem tira a sessão da espera");
        ef = m.Aplicar(Ev(111, "notificacao", aviso: "permission_prompt"), false);
        Ok(ef.Encerrados.Count == 0 && ef.PediuPermissaoSemPonte.Count == 0, "a notificação de permissão não fecha e não duplica o alerta");
        m.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "waiting", StatusEm = 105.2 }, 106);
        ef = m.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "busy", StatusEm = 120 }, 120);
        Ok(ef.Encerrados.Count == 1 && ef.Encerrados[0] == p && m.Pegar("s")!.Pedidos.Count == 0, "saiu de waiting: o pedido foi respondido no app e some");

        var m2 = new Sessoes();
        var p2 = new PedidoPermissao { Sessao = "s", Ferramenta = "Write", Chegou = 200 };
        m2.PedidoChegou(p2);
        ef = m2.Aplicar(Ev(205, "lendo", detalhe: "Lendo x.cs"), false);
        Ok(ef.Encerrados.Count == 1, "evento novo da sessão depois do pedido: some");
        var p3 = new PedidoPermissao { Sessao = "s", Ferramenta = "Write", Chegou = 300 };
        m2.PedidoChegou(p3);
        ef = m2.AplicarArquivo(new ArquivoDeSessao { SessaoId = "s", Status = "busy", StatusEm = 301 }, 301);
        Ok(ef.Encerrados.Count == 0, "busy sem ter passado por waiting não fecha o pedido");
        Ok(m2.PedidoSaiu(p3) && !m2.PedidoSaiu(p3), "pedido sai uma vez só");
        var m3 = new Sessoes();
        m3.Aplicar(Ev(1, "ouvindo"), false);
        Ok(m3.Aplicar(Ev(7, "notificacao", aviso: "permission_prompt"), false).PediuPermissaoSemPonte.Count == 1, "sem o hook da ilha: a notificação vira alerta sem botões");

        // dois pedidos da mesma sessão: quando o primeiro sai, o cartão vê outro número e refaz os botões
        var m4 = new Sessoes();
        var pa = new PedidoPermissao { Sessao = "s", Ferramenta = "Bash", Chegou = 400 };
        var pb = new PedidoPermissao { Sessao = "s", Ferramenta = "Bash", Chegou = 401 };
        m4.PedidoChegou(pa);
        m4.PedidoChegou(pb);
        long antes = m4.Pegar("s")!.Pedidos.FirstOrDefault()?.Numero ?? 0;
        m4.PedidoSaiu(pa);
        long depois = m4.Pegar("s")!.Pedidos.FirstOrDefault()?.Numero ?? 0;
        Ok(antes == pa.Numero && depois == pb.Numero && antes != depois && depois != 0, "o primeiro pedido saiu: a identidade do pedido mostrado muda");

        Ok(!PedidoPermissao.PassouCarencia(1000, 1000) && !PedidoPermissao.PassouCarencia(1000, 1000 + PedidoPermissao.CarenciaMs - 1)
            && PedidoPermissao.PassouCarencia(1000, 1000 + PedidoPermissao.CarenciaMs) && PedidoPermissao.PassouCarencia(1000, 60_000),
            $"Permitir surdo nos primeiros {PedidoPermissao.CarenciaMs} ms depois de aparecer, livre depois");
    }

    // ------------------------------------------------------------------ 4.7.0: the session files are enough

    private static ArquivoDeSessao Doc(double at, string status, string waitingFor = "", string id = "s", string entry = "claude-desktop") =>
        new() { SessaoId = id, Status = status, StatusEm = at, EsperandoPor = waitingFor, Entrypoint = entry, Cwd = @"C:\work\" + id };

    private static void FilesAlone()
    {
        var m = new Sessoes();
        m.AplicarArquivo(Doc(100, "busy"), 100);
        var s = m.Pegar("s")!;
        Ok(m.Principal() == s && s.Fase == Fase.Trabalhando && s.Texto == "Trabalhando" && s.Inicio == 100 && s.Projeto == "s", "files only: a busy session shows, with the project and since when");
        m.Tique(160);
        Ok(s.Texto == "Trabalhando" && m.ProximoPrazo() == null, "files only: a long turn stays on, with nothing to check on a clock");
        m.AplicarArquivo(Doc(160, "idle"), 160);
        Ok(m.Tique(161).Terminaram.Count == 0 && m.Principal() == s, "files only: 1 s idle is not the end yet");
        var end = m.Tique(163.1);
        Ok(end.Terminaram.Count == 1 && Math.Abs(end.Terminaram[0].Duracao - 60) < 0.01 && m.Principal() == null && s.Fase == Fase.Terminou, "files only: the end is announced with the right duration and leaves the island");
        m.AplicarArquivo(Doc(200, "busy"), 200);
        Ok(m.Principal() == s && s.Inicio == 200, "files only: the next turn shows again");
        m.AplicarArquivo(Doc(201.2, "idle"), 201.2);
        Ok(m.Tique(205).Terminaram.Count == 0 && m.Principal() == null, "files only: a turn under 2 s is not announced");

        var m2 = new Sessoes();
        m2.AplicarArquivo(Doc(100, "busy"), 100);
        m2.AplicarArquivo(Doc(110, "idle"), 110);
        m2.AplicarArquivo(Doc(111.5, "busy"), 111.5);
        Ok(m2.Tique(114).Terminaram.Count == 0 && m2.Pegar("s")!.Inicio == 111.5, "files only: a new message right after the answer starts another turn, with no notice");
        m2.AplicarArquivo(Doc(130, "idle"), 130);
        Ok(m2.Tique(133.1).Terminaram is [var (_, d2)] && Math.Abs(d2 - 18.5) < 0.01, "files only: that turn ends with its own duration");
        // the file was read late: the new "busy" is from before the end was settled
        m2.AplicarArquivo(Doc(132, "busy"), 134);
        Ok(m2.Principal()?.Inicio == 132, "files only: a busy written before the end was settled still counts");

        // sessions the queue knows
        var q = new Sessoes();
        q.Aplicar(Ev(100, "ouvindo"), false);
        q.Aplicar(Ev(120, "terminou"), false);
        q.AplicarArquivo(Doc(130, "busy"), 130);
        Ok(q.Pegar("s")!.Texto == "Pensando", "known by the queue: busy with no event is thinking, as before");
        q.AplicarArquivo(Doc(134, "idle"), 134);
        Ok(q.Tique(138).Terminaram.Count == 0, "known by the queue: a short turn it says nothing about (a slash command) stays quiet");
        q.AplicarArquivo(Doc(140, "busy"), 140);
        q.AplicarArquivo(Doc(155, "idle"), 155);
        Ok(q.Tique(158.1).Terminaram is [var (_, dq)] && dq == 15, "the queue went silent: the file announces the end on its own");
        var early = new Sessoes();
        early.AplicarArquivo(Doc(99.8, "busy"), 99.8);
        early.Aplicar(Ev(100, "ouvindo"), false);
        early.AplicarArquivo(Doc(130, "idle"), 130);
        Ok(early.Tique(133.1).Terminaram.Count == 0 && early.Pegar("s")!.Fase == Fase.Parada, "the queue spoke in this turn: no end from it means Esc or an error, as before");

        // the island opening: the queue's history may arrive after the session file
        var h = new Sessoes();
        h.AplicarArquivo(Doc(100, "busy"), 200, silent: true);
        h.Aplicar(Ev(50, "terminou"), true);
        Ok(h.Principal() != null, "history older than the file's last word does not hide a working session");
        h.Aplicar(Ev(105, "rodando", detalhe: "Build"), true);
        Ok(h.Principal()?.Texto == "Build", "history newer than it tells the step");
        h.Aplicar(Ev(60, "fim"), true);
        Ok(h.Principal() != null, "an end from before the session was opened again does not take it out");
        h.Aplicar(Ev(210, "fim"), false);
        Ok(h.Pegar("s") == null, "a real end does");

        // who shows on the file alone
        var p = new Sessoes();
        p.AplicarArquivo(Doc(100, "busy", id: "script", entry: "sdk-cli"), 100);
        p.AplicarArquivo(Doc(100, "busy", id: "term", entry: "cli"), 100);
        p.AplicarArquivo(Doc(100, "busy", id: "app"), 100);
        p.AplicarArquivo(Doc(100, "busy", id: "old", entry: ""), 100);
        Ok(p.Pegar("script") == null && p.Ordenadas().Count == 3, "a run of a script (claude -p, Agent SDK) does not show by its file alone");
        Ok(p.Pegar("term")!.OutsideApp && !p.Pegar("app")!.OutsideApp && !p.Pegar("old")!.OutsideApp, "a terminal session has no button of the desktop app");
        p.Aplicar(Ev(101, "ouvindo", "script"), false);
        p.AplicarArquivo(Doc(101.5, "busy", id: "script", entry: "sdk-cli"), 101.5);
        Ok(p.Pegar("script") is { OutsideApp: true } && p.Ordenadas().Count == 4, "a run of a script the queue tells of shows, as before");
        p.AplicarArquivo(Doc(90, "idle", id: "app"), 102);
        Ok(p.Pegar("app")!.Status == "busy", "an older file of the same session (left by another process) changes nothing");

        var shell = ArquivoDeSessao.Ler("{\"sessionId\":\"x\",\"status\":\"shell\",\"statusUpdatedAt\":5000,\"entrypoint\":\"cli\",\"kind\":\"interactive\"}")!;
        Ok(shell.Status == "idle" && shell.StatusEm == 5 && !shell.Headless, "\"shell\" (only a background command left) counts as finished");
        Ok(ArquivoDeSessao.Ler("{\"sessionId\":\"x\",\"status\":\"busy\",\"kind\":\"daemon-worker\"}")!.Headless, "Claude Code's own background processes are not sessions");
    }

    private static void Waiting()
    {
        var m = new Sessoes();
        m.AplicarArquivo(Doc(100, "busy"), 100);
        m.AplicarArquivo(Doc(110, "waiting", "permission prompt"), 110);
        var s = m.Pegar("s")!;
        Ok(s.Fase == Fase.Esperando && s.Texto == "Pedindo permissão" && s.NeedsPerson && m.ProximoPrazo() == 112.5, "waiting for a permission: shown right away, the notice in 2.5 s");
        Ok(m.Tique(111).PediuPermissaoSemPonte.Count == 0 && m.Tique(112.6).PediuPermissaoSemPonte.Count == 1 && m.Tique(120).PediuPermissaoSemPonte.Count == 0, "waiting for a permission: one notice, once");
        m.AplicarArquivo(Doc(125, "busy"), 125);
        Ok(!s.NeedsPerson && s.Fase == Fase.Trabalhando && s.Inicio == 100, "answered: back to work, in the same turn");
        m.AplicarArquivo(Doc(140, "idle"), 140);
        Ok(m.Tique(143.1).Terminaram is [var (_, d)] && d == 40, "the turn that waited ends with the whole duration");

        var ask = new Sessoes();
        ask.AplicarArquivo(Doc(100, "waiting", "input needed"), 100);
        Ok(ask.Pegar("s") is { Texto: "Fez uma pergunta", Wait: WaitKind.Question } && ask.Tique(103).PediuPermissaoSemPonte.Count == 1, "waiting for an answer: a question, with its notice");
        var dialog = new Sessoes();
        dialog.AplicarArquivo(Doc(100, "waiting", "dialog open"), 100);
        Ok(dialog.Pegar("s") is { Texto: "Esperando você", NeedsPerson: false } && dialog.ProximoPrazo() == null, "a dialog the person opened: shown, never a notice");
        Ok(new[] { "sandbox request", "worker request", "goal proposal" }.All(w => Doc(1, "waiting", w).Wait == WaitKind.Permission) && Doc(1, "busy", "permission prompt").Wait == WaitKind.None, "the other requests that need a yes or no");

        // with the permission hook installed, its alert (with buttons) is the only one
        var pipe = new Sessoes();
        pipe.AplicarArquivo(Doc(100, "busy"), 100);
        pipe.AplicarArquivo(Doc(110, "waiting", "permission prompt"), 110);
        var request = new PedidoPermissao { Sessao = "s", Ferramenta = "Bash", Chegou = 110.4 };
        pipe.PedidoChegou(request);
        Ok(pipe.Tique(115).PediuPermissaoSemPonte.Count == 0, "the request came through the hook: no second notice");
        Ok(pipe.PedidoSaiu(request) && pipe.Pegar("s")!.NeedsPerson && pipe.Tique(160).PediuPermissaoSemPonte.Count == 0, "the hook gave up: still waiting, with no new notice");
        var hookOnly = new Sessoes();
        hookOnly.AplicarArquivo(Doc(100, "busy"), 100);
        hookOnly.PedidoChegou(request);
        hookOnly.PedidoSaiu(request);
        Ok(hookOnly.Pegar("s")!.Texto == "Trabalhando", "answered before the file said waiting: back to work, not to a thinking nobody saw");

        // with the queue telling the same wait
        var late = new Sessoes();
        late.Aplicar(Ev(100, "ouvindo"), false);
        late.AplicarArquivo(Doc(110, "waiting", "input needed"), 110);
        int alerts = late.Tique(112.6).PediuPermissaoSemPonte.Count + late.Aplicar(Ev(116, "notificacao", aviso: "permission_prompt"), false).PediuPermissaoSemPonte.Count + late.Tique(120).PediuPermissaoSemPonte.Count;
        Ok(alerts == 1 && late.Pegar("s")!.Texto == "Fez uma pergunta", "the queue tells the same wait later: one notice in all, and the text stays");
        var soon = new Sessoes();
        soon.AplicarArquivo(Doc(110, "waiting", "permission prompt"), 110);
        alerts = soon.Aplicar(Ev(111, "notificacao", aviso: "permission_prompt"), false).PediuPermissaoSemPonte.Count + soon.Tique(114).PediuPermissaoSemPonte.Count;
        var first = new Sessoes();
        int queueFirst = first.Aplicar(Ev(110, "notificacao", aviso: "permission_prompt"), false).PediuPermissaoSemPonte.Count;
        first.AplicarArquivo(Doc(110.2, "waiting", "permission prompt"), 110.2);
        queueFirst += first.Tique(114).PediuPermissaoSemPonte.Count;
        Ok(alerts == 1 && queueFirst == 1 && first.Pegar("s")!.NeedsPerson, "the queue tells it sooner, or first: still one notice");

        var open = new Sessoes();
        open.AplicarArquivo(Doc(100, "waiting", "permission prompt"), 200, silent: true);
        open.AplicarArquivo(Doc(100, "waiting", "permission prompt"), 201);
        Ok(open.Principal() != null && open.Tique(205).PediuPermissaoSemPonte.Count == 0, "already waiting when the island opened: shown, with no notice");
        open.AplicarArquivo(Doc(210, "idle"), 210);
        Ok(open.Tique(213.1).Terminaram.Count == 0 && open.Principal() == null, "Esc on the request: gone, with no \"finished\"");

        var order = new Sessoes();
        order.AplicarArquivo(Doc(100, "waiting", "input needed", id: "a"), 100);
        order.AplicarArquivo(Doc(150, "busy", id: "b"), 150);
        Ok(order.Principal()!.Id == "a", "the session that needs the person comes before a newer one that is working");

        // the clock never spins: every deadline a tick resolves goes away
        var c = new Sessoes();
        c.AplicarArquivo(Doc(10, "busy", id: "a"), 10);
        c.AplicarArquivo(Doc(12, "idle", id: "a"), 12);
        c.AplicarArquivo(Doc(10, "waiting", "permission prompt", id: "b"), 10);
        c.AplicarArquivo(Doc(10, "waiting", "dialog open", id: "c"), 10);
        c.AplicarArquivo(Doc(11, "busy", id: "d"), 11);
        c.Aplicar(Ev(11, "notificacao", "e", aviso: "permission_prompt"), false);
        bool stuck = false;
        int steps = 0;
        for (double? t = c.ProximoPrazo(); t != null && steps < 50; t = c.ProximoPrazo(), steps++)
        {
            c.Tique(t.Value);
            if (c.ProximoPrazo() is double next && next <= t.Value) { stuck = true; break; }
        }
        Ok(!stuck && steps < 50, $"files only: the clock settles in {steps} steps");
    }

    private static void SourcesAndModels()
    {
        string? before = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        try
        {
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", null);
            var (sessions, queue) = ModuloClaude.Sources(new ConfigClaude());
            Ok(sessions.EndsWith(@"\.claude\sessions", StringComparison.Ordinal) && Path.IsPathRooted(sessions) && queue == null, "nothing configured: the session files are watched all the same (until 4.6.0 the module stayed silent)");
            (sessions, queue) = ModuloClaude.Sources(new ConfigClaude { ArquivoEventos = @" %TEMP%\q.jsonl ", PastaSessoes = @"D:\s" });
            Ok(sessions == @"D:\s" && queue == Environment.ExpandEnvironmentVariables(@"%TEMP%\q.jsonl"), "a configured queue and folder are used");
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", @"D:\claude-home");
            Ok(ModuloClaude.Sources(new ConfigClaude()).Sessions == @"D:\claude-home\sessions", "CLAUDE_CONFIG_DIR moves the folder, like in Claude Code");
        }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", before); }

        var today = new ConfigClaude().Modelos;
        var old = System.Text.Json.JsonSerializer.Deserialize<ConfigClaude>("{\"modelos\":[\"Opus 5.5\",\"Fable 5.1\",\"Sonnet 5.5\",\"Haiku 5.5\"],\"esperaSegundos\":30}")!;
        Ok(old.UpdateModels() && old.Modelos.SequenceEqual(today) && old.EsperaSegundos == 30 && !old.UpdateModels(), "the model list of an older version becomes today's, once, and nothing else changes");
        Ok(today.SequenceEqual(new[] { "Opus 5.6", "Fable 5.2", "Sonnet 5.6", "Haiku 5.5" }), "today's models");
        var mine = new ConfigClaude { Modelos = new() { "Opus 5.5", "Haiku 5.5" } };
        Ok(!mine.UpdateModels() && mine.Modelos.Count == 2, "a list the person edited stays");
    }

    private static bool Until(Func<bool> done, int ms = 15000)
    {
        long end = Environment.TickCount64 + ms;
        while (!done()) { if (Environment.TickCount64 > end) return false; Thread.Sleep(20); }
        return true;
    }

    private static void Steady()
    {
        var root = Path.Combine(Path.GetTempPath(), "ilha-teste-vigia-" + Guid.NewGuid().ToString("N")[..8]);
        var folder = Path.Combine(root, "a", "b");
        Directory.CreateDirectory(root);
        var seen = new List<string>();
        try
        {
            using (var w = new SteadyWatcher("teste", folder, "*.json", NotifyFilters.FileName | NotifyFilters.LastWrite, e => { lock (seen) seen.Add(e?.Name ?? "(all)"); }))
            {
                bool Saw(string name) => Until(() => { lock (seen) return seen.Contains(name); });
                Ok(!w.Watching, "a folder that does not exist: waiting for it");
                Directory.CreateDirectory(Path.Combine(root, "a"));
                Thread.Sleep(100);
                Directory.CreateDirectory(folder);
                Ok(Saw("(all)") && w.Watching, "the folder appears, one level at a time: found, and told to look at everything");
                File.WriteAllText(Path.Combine(folder, "one.json"), "{}");
                Ok(Saw("one.json"), "a file in it is told");
                Directory.Delete(Path.Combine(root, "a"), true);
                Ok(Until(() => !w.Watching), "the folder is deleted: waiting again");
                lock (seen) seen.Clear();
                Directory.CreateDirectory(folder);
                Ok(Saw("(all)") && w.Watching, "the folder is made again: found again");
                File.WriteAllText(Path.Combine(folder, "two.json"), "{}");
                Ok(Saw("two.json"), "and its files are told again");
            }
            lock (seen) seen.Clear();
            using (var w = new SteadyWatcher("teste", folder, "*.json", NotifyFilters.FileName, e => { lock (seen) seen.Add(e?.Name ?? "(all)"); }))
            {
                Thread.Sleep(150);
                lock (seen) Ok(w.Watching && seen.Count == 0, "a folder already there says nothing at the start");
            }
            File.WriteAllText(Path.Combine(folder, "three.json"), "{}");
            Thread.Sleep(150);
            lock (seen) Ok(seen.Count == 0, "closed: silent");

            // Windows keeps at most a buffer of changes while nobody is listening: with this one held, 400 of them cannot fit
            var hold = new ManualResetEventSlim();
            using (var w = new SteadyWatcher("teste", folder, "*.json", NotifyFilters.FileName, e => { hold.Wait(10_000); lock (seen) seen.Add(e?.Name ?? "(all)"); }, buffer: 4096))
            {
                for (int i = 0; i < 400; i++) File.WriteAllText(Path.Combine(folder, $"burst-{i:000}-{new string('x', 60)}.json"), "");
                hold.Set();
                Ok(Until(() => { lock (seen) return seen.Contains("(all)"); }), "more changes at once than it can hold: told to look at everything");
                File.WriteAllText(Path.Combine(folder, "four.json"), "{}");
                Ok(Until(() => { lock (seen) return seen.Contains("four.json"); }) && w.Watching, "and the watch goes on");
            }
            char? free = Enumerable.Range('D', 23).Select(c => (char)c).Where(c => !DriveInfo.GetDrives().Any(d => char.ToUpperInvariant(d.Name[0]) == c)).Select(c => (char?)c).LastOrDefault();
            if (free is { } letter)
                using (var w = new SteadyWatcher("teste", letter + @":\nowhere\sessions", "*.json", NotifyFilters.FileName, _ => { }))
                    Ok(!w.Watching, "a drive that is not there: waits, and nothing breaks");
            var pauses = new List<int>();
            for (int i = 0, p = 0; i < 12; i++) pauses.Add(p = SteadyWatcher.NextPause(p, 5));
            Ok(pauses[0] == 100 && pauses[1] == 200 && pauses[^1] == 60_000 && SteadyWatcher.NextPause(60_000, 20_000) == 100,
                $"a disk that does not tell of changes: tried again further and further apart, never in a loop ({string.Join(" ", pauses)} ms)");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static void SessionFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "ilha-teste-sessoes-" + Guid.NewGuid().ToString("N")[..8]);
        var folder = Path.Combine(root, "sessions");
        Directory.CreateDirectory(root);
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var read = new Dictionary<string, string>();
        var gone = new List<string>();
        var firsts = new List<bool>();
        System.Diagnostics.Process? child = null;
        string Json(string id, string status, int pid, long at) => $"{{\"pid\":{pid},\"sessionId\":\"{id}\",\"cwd\":\"C:/work/{id}\",\"status\":\"{status}\",\"statusUpdatedAt\":{at}}}";
        try
        {
            using var w = new VigiaDasSessoes(folder, (files, missing, first) =>
            {
                lock (read)
                {
                    foreach (var f in files) read[f.SessaoId] = f.Status;
                    foreach (var id in missing) { read.Remove(id); gone.Add(id); }
                    firsts.Add(first);
                }
            }, recheckMs: 400);
            string? Status(string id) { lock (read) return read.GetValueOrDefault(id); }
            Ok(Until(() => { lock (read) return firsts.Count == 1 && firsts[0]; }), "no folder yet (Claude Code not installed): the first reading comes, empty");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "1.json"), Json("a", "busy", me.Id, 1000));
            Ok(Until(() => Status("a") == "busy"), "the folder and a session appear with the island open");
            lock (read) Ok(!firsts.Skip(1).Any(f => f), "only the first reading is the opening one");
            File.WriteAllText(Path.Combine(folder, "1.json"), Json("a", "idle", me.Id, 2000));
            Ok(Until(() => Status("a") == "idle"), "a change of status arrives");

            // what a crash or a power cut leaves behind
            var dead = Path.Combine(folder, "2.json");
            File.WriteAllText(dead, Json("crashed", "busy", me.Id, 1000));
            File.SetLastWriteTimeUtc(dead, me.StartTime.ToUniversalTime().AddHours(-1));
            Ok(!VigiaDasSessoes.Vivo(me.Id, me.StartTime.ToUniversalTime().AddHours(-1)) && VigiaDasSessoes.Vivo(me.Id, DateTime.UtcNow), "a file older than the process with its pid is from another process");
            File.WriteAllText(Path.Combine(folder, "1.json"), Json("a", "busy", me.Id, 3000));
            Ok(Until(() => Status("a") == "busy" && Status("crashed") == null), "the session left behind by a crash does not show, even with its pid in use again");

            // the same session opened again by another process: the old file going away does not take it out
            File.WriteAllText(Path.Combine(folder, "3.json"), Json("a", "busy", me.Id, 4000));
            Thread.Sleep(250);
            File.Delete(Path.Combine(folder, "1.json"));
            Thread.Sleep(250);
            Ok(Status("a") == "busy", "a session with two files stays while one is left");
            File.Delete(Path.Combine(folder, "3.json"));
            Ok(Until(() => { lock (read) return gone.Contains("a"); }), "its last file goes away: the session is gone");

            // killed: the file stays and no event comes
            child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c pause") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true })!;
            File.WriteAllText(Path.Combine(folder, "4.json"), Json("killed", "busy", child.Id, 5000));
            bool there = Until(() => Status("killed") == "busy");
            child.Kill();
            child.WaitForExit(5000);
            Ok(there && Until(() => { lock (read) return gone.Contains("killed"); }), "a session whose process was killed is noticed with no event");
        }
        finally
        {
            try { child?.Kill(); } catch (InvalidOperationException) { }
            child?.Dispose();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static void ArquivoSessao()
    {
        var a = ArquivoDeSessao.Ler("{\"pid\":15384,\"sessionId\":\"e3\",\"cwd\":\"C:\\\\x\\\\ilha\",\"name\":\"Nome da sessão\",\"status\":\"waiting\",\"waitingFor\":\"permission prompt\",\"statusUpdatedAt\":1793545740461}");
        Ok(a != null && a.Pid == 15384 && a.SessaoId == "e3" && a.Status == "waiting" && a.Nome == "Nome da sessão" && Math.Abs(a.StatusEm - 1793545740.461) < 0.001, "lê pid, sessão, status, nome e a hora em segundos");
        Ok(ArquivoDeSessao.Ler("{\"pid\":1}") == null && ArquivoDeSessao.Ler("nada") == null, "sem sessionId ou quebrado: ignorado");
        Ok(ArquivoDeSessao.Ler("{\"sessionId\":\"x\",\"name\":\"ab\\ud83d\",\"status\":\"busy\"}") is { SessaoId: "x", Nome: "", Status: "busy" }, "a session whose name was cut in the middle of an emoji still shows (until 4.6.0 it closed the island)");
        var m = new Sessoes();
        m.AplicarArquivo(a!, 1793545741);
        Ok(m.Pegar("e3")!.Projeto == "ilha", "projeto tirado do cwd quando a fila não disse");
    }

    private static void Botao()
    {
        var (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.5 Alto · Ultracode");
        Ok(mo == "Opus 5.5" && es == "Alto · Ultracode" && nv == 2 && ul, "Opus 5.5 Alto · Ultracode: nível base 2 e Ultracode ligado");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.5 Alto");
        Ok(mo == "Opus 5.5" && es == "Alto" && nv == 2 && !ul, "Opus 5.5 Alto: nível 2, Ultracode desligado");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Haiku 5.5 · Ultracode");
        Ok(mo == "Haiku 5.5" && es == "Ultracode" && nv == null && ul, "Ultracode sem nível no botão");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.5 Máx · Ultracode");
        Ok(nv == 4 && ul && es == "Máx · Ultracode", "Máx com Ultracode");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Sonnet 5.5 Médio");
        Ok(mo == "Sonnet 5.5" && es == "Médio" && nv == 1 && !ul, "Sonnet 5.5 Médio: nível 1");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Haiku 5.5");
        Ok(mo == "Haiku 5.5" && es == null && nv == null, "sem esforço no botão");
        (mo, _, nv, _) = BotaoDoModelo.Ler("Modelo: Fable 5.1 Max · 1M");
        Ok(mo == "Fable 5.1" && nv == 4, "Max sem acento e extra que não é Ultracode");
        Ok(BotaoDoModelo.EhBotao("Modelo: x") && !BotaoDoModelo.EhBotao("Modelos"), "reconhece o botão");

        // English app
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Model: Opus 5.5 High · Ultracode");
        Ok(mo == "Opus 5.5" && es == "High · Ultracode" && nv == 2 && ul, "en: Model: Opus 5.5 High · Ultracode");
        (mo, _, nv, ul) = BotaoDoModelo.Ler("Model: Sonnet 5.5 Extra high");
        Ok(mo == "Sonnet 5.5" && nv == 3 && !ul, "en: Extra high (duas palavras) é nível 3, não High");
        Ok(BotaoDoModelo.Ler("Model: Opus 5.5 xHigh").Nivel == 3 && BotaoDoModelo.Ler("Model: Opus 5.5 Extra").Nivel == 3, "en: xHigh e Extra são nível 3");
        Ok(BotaoDoModelo.Ler("Model: Opus 5.5 Low").Nivel == 0 && BotaoDoModelo.Ler("Model: Opus 5.5 Medium").Nivel == 1 && BotaoDoModelo.Ler("Model: Opus 5.5 Max").Nivel == 4, "en: Low, Medium e Max");
        Ok(BotaoDoModelo.EhMenuDoModelo("Modelo: Opus 5.5 Alto · Ultracode") && BotaoDoModelo.EhMenuDoModelo("Model: Opus 5.5") && !BotaoDoModelo.EhMenuDoModelo("Mais modelos"), "o menu é achado pelo prefixo, mesmo com o nome novo do botão");
        Ok(BotaoDoModelo.EhEsforco("Esforço Alto") && BotaoDoModelo.EhEsforco("Effort High") && !BotaoDoModelo.EhEsforco("Mais modelos"), "item de esforço em português e inglês");

        // the Ultracode toggle and the effort text
        Ok(BotaoDoModelo.EhUltracode("Ultracode") && BotaoDoModelo.EhUltracode(" ultracode ") && BotaoDoModelo.EhUltracode("Ultracode Beta") && !BotaoDoModelo.EhUltracode("Ultracoder") && !BotaoDoModelo.EhUltracode("Alto"), "reconhece o interruptor do Ultracode pelo nome");
        Ok(BotaoDoModelo.Juntar("Alto", true) == "Alto · Ultracode" && BotaoDoModelo.Juntar("Alto", false) == "Alto" && BotaoDoModelo.Juntar(null, true) == "Ultracode" && BotaoDoModelo.Juntar(null, false) == null, "texto do esforço: nível + · Ultracode");
        Ok(BotaoDoModelo.BaseDe("Alto · Ultracode") == "Alto" && BotaoDoModelo.BaseDe("Ultracode") == null && BotaoDoModelo.BaseDe("Médio") == "Médio" && BotaoDoModelo.BaseDe(null) == null, "nível tirado do texto do esforço");
        Ok(BotaoDoModelo.Rotulos.Length == 5 && BotaoDoModelo.Rotulos[2] == "Alto", "5 níveis na ilha, sem o Ultracode no meio");
        Ok(BotaoDoModelo.Rotulo(2, true) == "Alto · Ultracode" && BotaoDoModelo.Rotulo(1, false) == "Médio" && BotaoDoModelo.Rotulo(null, true, "Extra high · Ultracode") == "Extra high · Ultracode" && BotaoDoModelo.Rotulo(null, false) == null, "o chip principal mostra Alto · Ultracode");
        var antes = new PainelLido("s", "Opus 5.5", "Alto", 2, false, null, false);
        var depois = antes with { Ultracode = true, Esforco = BotaoDoModelo.Juntar(BotaoDoModelo.BaseDe(antes.Esforco), true) };
        Ok(depois.Nivel == 2 && depois.Esforco == "Alto · Ultracode", "ligar o Ultracode guarda o nível base");
    }

    /// <summary>The names the app shows since December 2026 (read from it on 22/12/2026), without losing the older ones above.</summary>
    private static void AppOfDecember2026()
    {
        // a badge comes glued after the effort, with no "·" before it
        var (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.6 Máx Uso de 5× ou mais");
        Ok(mo == "Opus 5.6" && es == "Máx" && nv == 4 && !ul, $"new app: a usage badge glued after the effort ({mo} | {es} | {nv})");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.6 Máx · Ultracode Uso de 5× ou mais");
        Ok(mo == "Opus 5.6" && es == "Máx · Ultracode" && nv == 4 && ul, $"new app: a badge glued after Ultracode ({mo} | {es} | {nv})");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.6 Alto");
        Ok(mo == "Opus 5.6" && es == "Alto" && nv == 2 && !ul, "new app: no badge");
        (mo, es, nv, ul) = BotaoDoModelo.Ler("Modelo: Opus 5.6 · Máx · Ultracode");
        Ok(mo == "Opus 5.6" && es == "Máx · Ultracode" && nv == 4 && ul, "new app: the effort in a part of its own");
        (mo, es, nv, _) = BotaoDoModelo.Ler("Modelo: Opus 5.6 1M Máx");
        Ok(mo == "Opus 5.6 1M" && es == "Máx" && nv == 4, "new app: the 1M context stays with the model name");
        (mo, es, nv, _) = BotaoDoModelo.Ler("Modelo: Haiku 5.5 Uso de 5× ou mais");
        Ok(mo == "Haiku 5.5" && es == null && nv == null, $"new app: a model with no effort, only the badge ({mo})");
        (mo, _, nv, ul) = BotaoDoModelo.Ler("Model: Sonnet 5.6 Extra high 2x or more usage");
        Ok(mo == "Sonnet 5.6" && nv == 3 && !ul, "en: a badge after a two-word level");
        Ok(new[] { "Opus 5.6", "Sonnet 5.6", "Haiku 5.5", "Fable 5.2" }.All(m => BotaoDoModelo.Ler($"Modelo: {m} Máx") is var l && l.Modelo == m && l.Nivel == 4), "the four models of today at Máx");

        // layouts that keep the effort in a button of its own
        Ok(BotaoDoModelo.IsEffortButton("Esforço: Máx, Ultracode") && BotaoDoModelo.IsEffortButton("Effort: High") && !BotaoDoModelo.IsEffortButton("Esforço Alto"), "effort button of its own recognized; the menu item is not it");
        var so = BotaoDoModelo.ReadEffort("Esforço: Máx, Ultracode");
        Ok(so.Nivel == 4 && so.Ultracode && so.Esforco == "Máx · Ultracode" && BotaoDoModelo.ReadEffort("Effort: Extra high").Nivel == 3, "effort button of its own read");

        // the effort list by name: a model with fewer levels never gets the wrong one
        string[] cinco = { "Baixo", "Médio Recomendado", "Alto", "Extra", "Máx 3.5x ou mais de uso" };
        Ok(Enumerable.Range(0, 5).All(k => BotaoDoModelo.LevelItem(cinco, k) == k), "effort list: every level by its name, badge and all");
        Ok(BotaoDoModelo.LevelItem(new[] { "Low", "Medium", "High", "Max" }, 4) == 3 && BotaoDoModelo.LevelItem(new[] { "Low", "Medium", "High", "Max" }, 3) == -1, "effort list with 4 levels: Max is the fourth and Extra is not there");
        Ok(BotaoDoModelo.LevelItem(new[] { "a", "b", "c", "d", "e" }, 2) == 2 && BotaoDoModelo.LevelItem(new[] { "a", "b", "c" }, 2) == -1, "unknown names: by position, only with the usual 5");

        // items of the model menu
        Ok(BotaoDoModelo.ModelName("Opus 5.6") == "Opus 5.6" && BotaoDoModelo.ModelName("Opus 5.6 O mais capaz para trabalho difícil") == "Opus 5.6"
            && BotaoDoModelo.ModelName("Sonnet 5.6 1M Contexto longo") == "Sonnet 5.6 1M" && BotaoDoModelo.ModelName("Padrão") == "Padrão", "item of the model menu without its description");

        // the permission mode is a line of text now, and the button beside it is where the click goes
        Ok(ModosDePermissao.DoBotao("Modo de permissão: Ignorar permissões") == "Ignorar permissões" && ModosDePermissao.DoBotao("Permission mode: Bypass permissions") == "Ignorar permissões", "permission mode read from the line of text, in Portuguese and English");
        Ok(ModosDePermissao.DoBotao("Planejamento") == "Plano" && ModosDePermissao.DoBotao("Plan") == "Plano" && ModosDePermissao.DoBotao("Aceitar edições Aprova só as edições") == "Aceitar edições"
            && ModosDePermissao.DoBotao("Auto") == "Automático" && ModosDePermissao.DoBotao("Don\u2019t ask") == "Não perguntar", "new names and the English ones become the island's mode");
        Ok(ModosDePermissao.OfQuickButton("Alternar para Automático") == "Automático" && ModosDePermissao.OfQuickButton("Switch to Auto") == "Automático" && ModosDePermissao.OfQuickButton("Automático") == null && ModosDePermissao.OfQuickButton("Alternar para outra conta") == null, "quick button: the mode it goes to");
        Ok(!ModosDePermissao.EhBotao("Alternar para Automático") && !ModosDePermissao.EhBotao("Modo rápido ativado") && ModosDePermissao.EhBotao("Ignorar permissões") && ModosDePermissao.EhBotao("Automático") && ModosDePermissao.EhBotao("Modo: Plano"), "the quick button and the fast mode are not the current mode; the older buttons still are");
        Ok(ModosDePermissao.IsPlusMenuItem("Modo de permissão Ignorar permissões") && ModosDePermissao.IsPlusMenuItem("Permission mode") && !ModosDePermissao.IsPlusMenuItem("Adicionar arquivos"), "item of the + menu that opens the modes");
        var linhas = ModosDePermissao.ModeLines.ToList();
        Ok(linhas.Contains("Modo de permissão: Ignorar permissões") && linhas.Contains("Permission mode: Plan") && linhas.All(l => ModosDePermissao.DoBotao(l) != null), "every line searched on screen is of a known mode");
        Ok(ModosDePermissao.Nomes.All(n => ModosDePermissao.DoBotao(n) == n && ModosDePermissao.Rotulo(n) == n), "the 5 modes of the card keep their names");

        // the window: the session's name goes in the title
        Ok(PonteClaudeApp.IsAppTitle("Claude") && PonteClaudeApp.IsAppTitle("arrumar o build \u2014 Claude") && PonteClaudeApp.IsAppTitle("fix the build - Claude"), "app window with and without the session's name in the title");
        Ok(!PonteClaudeApp.IsAppTitle("Claude · Relatório") && !PonteClaudeApp.IsAppTitle("") && !PonteClaudeApp.IsAppTitle("Claude Code") && !PonteClaudeApp.IsAppTitle("notas sobre o Claude"), "artifact window and other windows are left out");
    }

    private static void Protocolo()
    {
        var p = ProtocoloPermissao.LerPedido("{\"v\":1,\"sessao\":\"s\",\"ferramenta\":\"Bash\",\"resumo\":\"git push\",\"cwd\":\"C:\\\\a\\\\b\"}");
        Ok(p != null && p.Sessao == "s" && p.Ferramenta == "Bash" && p.Resumo == "git push" && p.Cwd == "C:\\a\\b", "lê o pedido do hook");
        Ok(ProtocoloPermissao.LerPedido("{\"sessao\":\"s\"}") == null && ProtocoloPermissao.LerPedido("x") == null, "pedido sem ferramenta ou quebrado: recusado");
        Ok(ProtocoloPermissao.LerResposta(ProtocoloPermissao.Recebido(110)).Espera == 110, "recebido diz quanto esperar");
        Ok(ProtocoloPermissao.LerResposta(ProtocoloPermissao.Decisao("allow")).Decisao == "allow", "allow");
        var d = ProtocoloPermissao.LerResposta(ProtocoloPermissao.Decisao("deny"));
        Ok(d.Decisao == "deny" && d.Mensagem == "Negado pela ilha.", "deny com mensagem");
        Ok(ProtocoloPermissao.LerResposta(ProtocoloPermissao.Decisao(null)).Decisao == null && ProtocoloPermissao.LerResposta("{\"decisao\":\"talvez\"}").Decisao == null, "sem decisão e decisão estranha viram nada");
    }

    private static string? Cliente(string nome, string pedido, Action<NamedPipeClientStream>? depoisDoRecebido = null)
    {
        using var c = new NamedPipeClientStream(".", nome, PipeDirection.InOut, PipeOptions.Asynchronous);
        c.Connect(1000);
        var b = Encoding.UTF8.GetBytes(pedido + "\n");
        c.Write(b);
        c.Flush();
        var ack = ProtocoloPermissao.LerLinha(c, CancellationToken.None).Result;
        if (ack == null || ProtocoloPermissao.LerResposta(ack).Espera == null) return "sem recebido";
        if (depoisDoRecebido != null) { depoisDoRecebido(c); return null; }
        using var cts = new CancellationTokenSource(5000);
        return ProtocoloPermissao.LerLinha(c, cts.Token).Result;
    }

    private static void PipeDePontaAPonta()
    {
        string nome = "ilha-permissao-teste-" + Guid.NewGuid().ToString("N")[..8];
        string? proxima = "allow";
        var tirados = 0;
        var chegou = new List<ProtocoloPermissao.Pedido>();
        using var serv = new ServidorPermissao(nome, () => 30, (p, responder) =>
        {
            lock (chegou) chegou.Add(p);
            var d = proxima;
            if (d != "esperar") Task.Run(() => { Thread.Sleep(50); responder(d); });
            return () => Interlocked.Increment(ref tirados);
        });
        Thread.Sleep(100);
        string pedido = "{\"v\":1,\"sessao\":\"s\",\"ferramenta\":\"Bash\",\"resumo\":\"git push\",\"cwd\":\"C:\\\\x\"}";
        var r1 = Cliente(nome, pedido);
        Ok(r1 != null && ProtocoloPermissao.LerResposta(r1).Decisao == "allow", "cliente pede, servidor responde allow");
        proxima = "deny";
        var r2 = Cliente(nome, pedido);
        Ok(r2 != null && ProtocoloPermissao.LerResposta(r2).Decisao == "deny", "deny");
        proxima = null;
        var r3 = Cliente(nome, pedido);
        Ok(r3 != null && ProtocoloPermissao.LerResposta(r3).Decisao == null, "sem decisão: o hook cai no diálogo normal");
        proxima = "esperar";
        int antes = Volatile.Read(ref tirados);
        Cliente(nome, pedido, c => c.Dispose());
        var fim = Environment.TickCount64 + 3000;
        while (Volatile.Read(ref tirados) == antes && Environment.TickCount64 < fim) Thread.Sleep(20);
        Ok(Volatile.Read(ref tirados) > antes, "o hook desistiu (conexão fechou): o pedido sai da ilha");
        // pedido quebrado: o servidor fecha sem chamar a ilha
        int n;
        lock (chegou) n = chegou.Count;
        using (var c = new NamedPipeClientStream(".", nome, PipeDirection.InOut))
        {
            c.Connect(1000);
            c.Write(Encoding.UTF8.GetBytes("isto não é json\n"));
            c.Flush();
            var lido = new byte[16];
            int k = 0;
            try { k = c.Read(lido, 0, lido.Length); } catch (IOException) { }
            Ok(k == 0, "pedido quebrado: fecha sem resposta");
        }
        lock (chegou) Ok(chegou.Count == n && chegou.All(p => p.Ferramenta == "Bash"), "a ilha só vê pedido válido");
        // segunda ilha com o mesmo nome não abre (primeira instância)
        bool segunda = true;
        try { using var s2 = NamedPipeServerStreamAcl.Create(nome, PipeDirection.InOut, 16, PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance, 0, 0, null); }
        catch (UnauthorizedAccessException) { segunda = false; }
        catch (IOException) { segunda = false; }
        Ok(!segunda, "outro processo não consegue criar o mesmo pipe antes da ilha (FirstPipeInstance)");
    }

    // ------------------------------------------------------------------ hook em python

    private static string? AcharHook()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && d != null; i++, d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "ferramentas", "hook_permissao.py");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    private static readonly string LogDoHook = Path.Combine(Path.GetTempPath(), "ilha-hook-teste.log");

    private static string UltimaDoLog()
    {
        try { return File.ReadAllLines(LogDoHook).LastOrDefault() ?? ""; } catch (IOException) { return ""; }
    }

    private static (int Codigo, string Saida, long Ms) RodarHook(string hook, string pipe, string entrada, int espera = 20)
    {
        var psi = new ProcessStartInfo("python", $"-I \"{hook}\" --pipe {pipe} --espera {espera} --log \"{LogDoHook}\"")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        p.StandardInput.Write(entrada);
        p.StandardInput.Close();
        var saida = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return (-1, "", sw.ElapsedMilliseconds); }
        return (p.ExitCode, saida.Result.Trim(), sw.ElapsedMilliseconds);
    }

    private static void HookPython()
    {
        var hook = AcharHook();
        if (hook == null) { Info("hook_permissao.py não encontrado perto do exe (pulado)"); return; }
        string nome = "ilha-permissao-teste-" + Guid.NewGuid().ToString("N")[..8];
        string entrada = "{\"session_id\":\"s-9\",\"cwd\":\"C:\\\\proj\\\\ilha\",\"hook_event_name\":\"PermissionRequest\",\"tool_name\":\"Bash\",\"tool_input\":{\"command\":\"git push origin main\",\"description\":\"texto que não vai\"}}";
        (int, string, long) r;
        try { r = RodarHook(hook, nome, entrada); }
        catch (System.ComponentModel.Win32Exception) { Info("python não está no PATH (pulado)"); return; }
        Ok(r.Item1 == 0 && r.Item2 == "" && r.Item3 < 5000, $"sem ilha aberta: sai 0 sem saída ({r.Item3} ms)");

        ProtocoloPermissao.Pedido? visto = null;
        string? decisao = "allow";
        using var serv = new ServidorPermissao(nome, () => 20, (p, responder) =>
        {
            visto = p;
            var d = decisao;
            Task.Run(() => { Thread.Sleep(80); responder(d); });
            return () => { };
        });
        Thread.Sleep(100);
        r = RodarHook(hook, nome, entrada);
        Ok(r.Item1 == 0 && r.Item2.Contains("\"hookEventName\": \"PermissionRequest\"") && r.Item2.Contains("\"behavior\": \"allow\""), "permitir: devolve decision allow" + (r.Item2.Length == 0 ? " (log do hook: " + UltimaDoLog() + ")" : ""));
        Ok(visto != null && visto.Ferramenta == "Bash" && visto.Resumo == "git push origin main" && visto.Sessao == "s-9" && !visto.Resumo.Contains("texto"), "o pedido leva o comando (não a descrição), a sessão e o cwd");
        decisao = "deny";
        r = RodarHook(hook, nome, entrada);
        Ok(r.Item1 == 0 && r.Item2.Contains("\"behavior\": \"deny\"") && r.Item2.Contains("Negado pela ilha"), "negar: devolve deny com mensagem");
        decisao = null;
        r = RodarHook(hook, nome, entrada);
        Ok(r.Item1 == 0 && r.Item2 == "", "sem decisão: sai sem saída (diálogo normal)");
        visto = null;
        r = RodarHook(hook, nome, entrada.Replace("\"Bash\"", "\"AskUserQuestion\""));
        Ok(r.Item1 == 0 && r.Item2 == "" && visto == null, "AskUserQuestion: sai na hora sem perguntar à ilha");
        r = RodarHook(hook, nome, entrada.Replace("\"Bash\"", "\"ExitPlanMode\""));
        Ok(r.Item1 == 0 && r.Item2 == "" && visto == null, "ExitPlanMode: idem");
        r = RodarHook(hook, nome, entrada.Replace("\"cwd\"", "\"agent_id\":\"sub-1\",\"cwd\""));
        Ok(r.Item1 == 0 && r.Item2 == "" && visto == null, "subagente: sai na hora (sem diálogo em paralelo, esperar travaria)");
        r = RodarHook(hook, nome, "isto não é json");
        Ok(r.Item1 == 0 && r.Item2 == "", "entrada quebrada: sai 0 sem saída");
    }

    // ------------------------------------------------------------------ look

    /// <summary>
    /// The pill and the card, drawn into a picture by their own code (the logo is a strip of frames and is left out). The
    /// buttons that go through the bridge are only where it can reach: in a session of the desktop app.
    /// </summary>
    private static void Look()
    {
        using var g = new Grafico();
        var p = new Palco(g);
        using var entry = new Entrada();
        // an island that never opened: all the card asks it is whether it is the open one
        var island = (Ilha)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Ilha));
        var services = new Servicos
        {
            Ilha = island, Entrada = entry, Sons = null!, Atalhos = null!, Indicadores = null!, Menu = null!,
            ContextoAtual = null!, Config = null!, SalvarModulo = null!, Avisar = null!,
        };
        using var bridge = new PonteClaudeApp();
        double now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var activities = new List<AtividadeClaude>();
        AtividadeClaude With(params ArquivoDeSessao[] files)
        {
            var m = new Sessoes();
            foreach (var f in files) m.AplicarArquivo(f, now);
            var a = new AtividadeClaude(services, m, bridge, () => now, () => new ConfigClaude());
            a.Atualizar();
            activities.Add(a);
            return a;
        }
        AtividadeClaude app = With(Doc(now - 60, "busy", id: "app")), terminal = With(Doc(now - 60, "busy", id: "terminal", entry: "cli")),
            asks = With(Doc(now - 60, "waiting", "input needed", id: "terminal", entry: "cli"), Doc(now - 90, "busy", id: "app"));
        var scenes = new List<Cena>
        {
            app.Criar(p, Forma.Compacta), app.Criar(p, Forma.Expandida), terminal.Criar(p, Forma.Compacta), terminal.Criar(p, Forma.Expandida),
            asks.Criar(p, Forma.Compacta), asks.Criar(p, Forma.Expandida),
        };
        Cena inApp = scenes[1], outside = scenes[3], both = scenes[5];
        Ok(inApp.Botoes.Count == 4, $"card of a session in the app: model, effort, permission mode and message ({inApp.Botoes.Count} buttons)");
        Ok(outside.Botoes.Count == 0 && Math.Abs(inApp.Tamanho.Y - outside.Tamanho.Y - 68) < 0.01f, $"card of a session in a terminal: no button that does nothing, and no room left for them ({outside.Botoes.Count} buttons)");
        Ok(both.Botoes.Count == 1 && both.Botoes[0].Area.Bottom <= both.Tamanho.Y + 2, "with another session at work: only the row that shows it");
        string png = Path.Combine(Path.GetTempPath(), "ilha-claude.png");
        File.Delete(png);
        Offscreen.Scenes(png, p, scenes);
        Ok(File.Exists(png), "pill and card drawn in " + png);
        foreach (var s in scenes) s.Soltar();
        foreach (var a in activities) a.Dispose();
    }

    // ------------------------------------------------------------------ sondas (só leitura)

    private static void SondaSessoes()
    {
        var pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions");
        if (!Directory.Exists(pasta)) { Info("sem ~/.claude/sessions (pulado)"); return; }
        var lidos = Directory.GetFiles(pasta, "*.json").Select(f => { try { return ArquivoDeSessao.Ler(File.ReadAllText(f)); } catch (IOException) { return null; } }).Where(a => a != null).ToList();
        var status = string.Join(", ", lidos.GroupBy(a => a!.Status.Length > 0 ? a!.Status : "sem status").Select(g => $"{g.Count()} {g.Key}"));
        Info($"sonda: {lidos.Count} arquivos de sessão legíveis ({status}); {lidos.Count(a => a!.Nome.Length > 0)} com nome");
    }

    private static void SondaApp()
    {
        using var ponte = new PonteClaudeApp();
        RespostaPonte? r = null;
        using var pronto = new ManualResetEventSlim();
        ponte.Estado(x => { r = x; pronto.Set(); });
        pronto.Wait(15000);
        if (r == null) { Info("sonda: a ponte não respondeu em 15 s"); return; }
        if (!r.Ok) { Info("sonda: " + (r.Erro ?? "erro") + " (pulado)"); return; }
        int comModelo = r.Paineis.Count(p => p.Modelo != null);
        int comEsforco = r.Paineis.Count(p => p.Nivel != null);
        int comNome = r.Paineis.Count(p => p.Nome != null);
        Ok(comNome == 0 || comModelo > 0, $"sonda: app do Claude lido, {r.Paineis.Count} painéis, {comNome} com nome, {comModelo} com modelo, {comEsforco} com esforço");
        // o alvo da ponte é o nome do arquivo de sessão: confere que bate com o cabeçalho dos painéis
        var pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions");
        if (comNome > 0 && Directory.Exists(pasta))
        {
            var nomes = Directory.GetFiles(pasta, "*.json").Select(f => { try { return ArquivoDeSessao.Ler(File.ReadAllText(f))?.Nome; } catch (IOException) { return null; } })
                .Where(n => !string.IsNullOrEmpty(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int batem = r.Paineis.Count(p => p.Nome != null && nomes.Contains(p.Nome));
            Ok(batem > 0, $"sonda: {batem} de {comNome} painéis com o mesmo nome de um arquivo de sessão (é assim que a ponte acha a sessão)");
        }
    }
}
