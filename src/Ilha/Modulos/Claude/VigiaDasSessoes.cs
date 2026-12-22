using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ilha.Claude;

/// <summary>
/// Vigia ~/.claude/sessions/*.json (um arquivo por sessão aberta, com status busy, idle ou waiting) por
/// FileSystemWatcher. É o que mostra que ele parou por Esc ou erro (o Stop não roda) e quando espera permissão.
/// Formato não documentado: tudo é opcional, e arquivo ilegível é ignorado.
/// The folder may appear later (Claude Code installed with the island open) or be made again: the watch follows it.
/// </summary>
internal sealed class VigiaDasSessoes : IDisposable
{
    private readonly string _pasta;
    private readonly Action<List<ArquivoDeSessao>, List<string>, bool> _mudou;
    private readonly SteadyWatcher _vigia;
    private readonly Timer _espera;
    // a process that dies writes nothing: with some session working, the folder is looked at again after this long
    private readonly Timer _recheck;
    private readonly int _recheckMs;
    private bool _first = true;
    private readonly object _trava = new();
    // arquivo -> sessão, para saber qual sessão sumiu quando o arquivo é apagado
    private readonly Dictionary<string, string> _conhecidos = new(StringComparer.OrdinalIgnoreCase);
    private bool _fechado;

    /// <param name="mudou">Numa thread do sistema: os arquivos lidos agora, as sessões cujo arquivo sumiu e se é a leitura da abertura.</param>
    public VigiaDasSessoes(string pasta, Action<List<ArquivoDeSessao>, List<string>, bool> mudou, int recheckMs = 60_000)
    {
        _recheckMs = recheckMs;
        _pasta = pasta;
        _mudou = mudou;
        _espera = new Timer(_ => SafeRead(), null, Timeout.Infinite, Timeout.Infinite);
        _recheck = new Timer(_ => SafeRead(), null, Timeout.Infinite, Timeout.Infinite);
        _vigia = new SteadyWatcher("claude", pasta, "*.json", NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size, _ => Agendar());
        _espera.Change(0, Timeout.Infinite);
    }

    private void Agendar()
    {
        try { if (!_fechado) _espera.Change(80, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>On a timer's thread, where an exception would take the whole island down.</summary>
    private void SafeRead()
    {
        try { Ler(); }
        catch (Exception e) { Log.Escrever("claude: pasta de sessões não lida: " + e.Message); }
    }

    private void Ler()
    {
        var lidos = new List<ArquivoDeSessao>();
        var sumiram = new List<string>();
        lock (_trava)
        {
            if (_fechado) return;
            var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] arquivos;
            try { arquivos = Directory.GetFiles(_pasta, "*.json"); }
            catch (IOException) { arquivos = Array.Empty<string>(); }
            catch (UnauthorizedAccessException) { arquivos = Array.Empty<string>(); }
            foreach (var a in arquivos)
            {
                string texto;
                DateTime written;
                try
                {
                    using var fs = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var sr = new StreamReader(fs);
                    texto = sr.ReadToEnd();
                    written = File.GetLastWriteTimeUtc(fs.SafeFileHandle);
                }
                // sendo gravado agora: continua valendo o que já se sabia dele, e a próxima mudança relê
                catch (IOException) { vistos.Add(a); Agendar(); continue; }
                catch (UnauthorizedAccessException) { vistos.Add(a); continue; }
                var s = ArquivoDeSessao.Ler(texto);
                if (s == null && _conhecidos.ContainsKey(a)) { vistos.Add(a); continue; }
                // arquivo que ficou para trás de um processo que já fechou (ficaria "busy" para sempre)
                if (s == null || s.Pid > 0 && !Vivo(s.Pid, written)) continue;
                vistos.Add(a);
                _conhecidos[a] = s.SessaoId;
                lidos.Add(s);
            }
            foreach (var (a, id) in new Dictionary<string, string>(_conhecidos))
            {
                if (vistos.Contains(a)) continue;
                _conhecidos.Remove(a);
                // the same session opened again by another process has another file, and is still there
                if (!_conhecidos.ContainsValue(id)) sumiram.Add(id);
            }
            _recheck.Change(lidos.Any(s => s.Status is "busy" or "waiting") ? _recheckMs : Timeout.Infinite, Timeout.Infinite);
            // told with the lock held: two readings never arrive in the wrong order (the callback only posts)
            bool first = _first;
            _first = false;
            _mudou(lidos, sumiram, first);
        }
    }

    /// <summary>
    /// The process that wrote the file is the one with that pid now. Windows reuses pids, and a crash (or the PC losing
    /// power) leaves the file behind saying "busy": a process that started after the file was last written is another one.
    /// </summary>
    internal static bool Vivo(int pid, DateTime writtenUtc)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited && p.StartTime.ToUniversalTime() <= writtenUtc.AddSeconds(5);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }
    }

    public void Dispose()
    {
        lock (_trava) _fechado = true;
        _vigia.Dispose();
        _espera.Dispose();
        _recheck.Dispose();
    }
}
