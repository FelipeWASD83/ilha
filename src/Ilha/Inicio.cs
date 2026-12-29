using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Ilha;

/// <summary>
/// Iniciar com o Windows: valor "Ilha" em HKCU\...\Run (só o usuário, sem admin). Quem grava é só a cópia
/// instalada em %LOCALAPPDATA%\Programs\Ilha: a compilação da pasta do projeto muda a cada build e pode ser barrada
/// pelo Smart App Control, e aí a ilha não abriria no login.
/// </summary>
internal static class Inicio
{
    private const string CHAVE = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string NOME = "Ilha";
    private const string TaskName = "Desktop Glow - Ilha";
    // where the Task Manager writes that the person turned an entry off
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    // the first call only repeats the saved choice when the app opens; a different value later is the person choosing
    private static bool? _last;

    public static string PastaInstalada => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ilha");

    public static bool Instalada =>
        Environment.ProcessPath is { } p && string.Equals(Path.GetDirectoryName(p)?.TrimEnd('\\'), PastaInstalada.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static bool Ligado()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(CHAVE);
            return k?.GetValue(NOME) is string;
        }
        catch { return false; }
    }

    /// <summary>Aplica a escolha da config. Fora da cópia instalada não grava nada (só registra no log).</summary>
    public static void Definir(bool ligado)
    {
        if (!Instalada)
        {
            Log.Escrever("iniciar com o Windows: esta não é a cópia instalada, nada gravado no Run");
            return;
        }
        bool chosen = _last != null && _last != ligado;
        _last = ligado;
        try
        {
            ApplyToTask(Environment.ProcessPath!, ligado, chosen);
            if (chosen)
            {
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
                approved?.DeleteValue(NOME, false);
            }
            using var k = Registry.CurrentUser.OpenSubKey(CHAVE, true);
            if (k == null) return;
            if (ligado) k.SetValue(NOME, $"\"{Environment.ProcessPath}\"");
            else if (k.GetValue(NOME) != null) k.DeleteValue(NOME);
            Log.Escrever("iniciar com o Windows: " + (ligado ? "ligado" : "desligado"));
        }
        catch (Exception e) { Log.Escrever("iniciar com o Windows: " + e.Message); }
    }

    /// <summary>
    /// The Desktop Glow setup also opens the app at logon with a scheduled task, ahead of the Run queue, so the switch has
    /// to rule it too. Turned off, not deleted: choosing "on" again brings the early start back. Only the task that opens
    /// this copy is touched, and only the person's own choice turns it on.
    /// </summary>
    private static void ApplyToTask(string target, bool on, bool chosen)
    {
        if (on && !chosen) return;
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type == null) return;
        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            dynamic task;
            try
            {
                service.Connect();
                task = service.GetFolder("\\").GetTask(TaskName);
            }
            catch (Exception e) when (e is IOException or COMException or UnauthorizedAccessException) { return; }
            string xml = WebUtility.HtmlDecode((string)task.Xml);
            if (xml.Contains(target, StringComparison.OrdinalIgnoreCase) && (bool)task.Enabled != on) task.Enabled = on;
        }
        finally { Marshal.FinalReleaseComObject(service); }
    }
}
