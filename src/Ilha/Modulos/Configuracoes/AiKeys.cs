using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Ilha.IA;

namespace Ilha.Configuracoes;

/// <summary>
/// The OpenAI and Anthropic keys as the settings window handles them: it can store one, test it, remove it and ask
/// whether there is one. It never gets a key back, so there is nothing it could show by mistake.
/// </summary>
internal sealed record AiKeys(
    Func<string, bool> Stored,
    Func<string, string, bool> Store,
    Action<string> Remove,
    Func<string, CancellationToken, Task<(bool Ok, string Message)>> Test)
{
    /// <summary>The two sides: what the AI client calls them, and the name the person knows.</summary>
    public static readonly (string Side, string Name)[] Providers = { ("openai", "OpenAI"), ("claude", "Anthropic") };

    private static AiKeys? _real;

    /// <summary>The ones the translator reads: Ilha/openai and Ilha/anthropic in Windows Credential Manager.</summary>
    public static AiKeys Real => _real ??= InCredentialManager("");

    /// <summary>`prefix` goes before the credential name: the tests write under names of their own, never on the real ones.</summary>
    internal static AiKeys InCredentialManager(string prefix, HttpMessageHandler? transport = null)
    {
        var client = new ClienteIA(name => Credenciais.Ler(prefix + name), transport);
        string Name(string side) => prefix + ClienteIA.NomeDaCredencial(side);
        return new AiKeys(side => Credenciais.Existe(Name(side)), (side, key) => Credenciais.Gravar(Name(side), key), side => Credenciais.Apagar(Name(side)), client.TestarChave);
    }

    /// <summary>For the tests: keys that only live in `keys`, and a test that answers without any network.</summary>
    internal static AiKeys InMemory(Dictionary<string, string>? keys = null, Func<string, CancellationToken, Task<(bool Ok, string Message)>>? test = null)
    {
        var d = keys ?? new Dictionary<string, string>();
        return new AiKeys(d.ContainsKey, (side, key) => { d[side] = key; return true; }, side => d.Remove(side), test ?? ((_, _) => Task.FromResult((true, ""))));
    }

    /// <summary>What was pasted, ready to store; null when it cannot be a whole key (too short, or with a space in the middle).</summary>
    public static string? Clean(string pasted)
    {
        string key = pasted.Trim();
        return key.Length < 20 || key.Any(char.IsWhiteSpace) ? null : key;
    }
}
