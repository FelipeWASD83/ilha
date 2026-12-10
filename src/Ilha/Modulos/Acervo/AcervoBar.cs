using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Ilha.Acervo;

/// <summary>One game of Acervo's recent row, as Acervo sends it.</summary>
internal sealed record BarGame(string Id, string Name, string Image, Vortice.Mathematics.Color4 Color, bool Current, bool Playing);

/// <summary>
/// The contract with Acervo (his game library, `acervo/docs/canal-da-ilha.md`): Acervo serves the named pipe
/// `\\.\pipe\Acervo.Bar`, UTF-8, one JSON object per line both ways, unknown fields ignored.
/// From Acervo: `hello` on connection, then `bar` (`show`, `games`: id, name, image, color, current, playing) whenever
/// the row or the window changes. From the island: `island` (where the compact pill sits, physical pixels), `showing`
/// (the bar is on the pill or not) and `open` (a game was clicked).
/// </summary>
internal static class AcervoProtocol
{
    public const string PipeName = "Acervo.Bar";
    public const int MaxGames = 9;

    public static string Island(int centerX, int top, int height) =>
        new JsonObject { ["cmd"] = "island", ["x"] = centerX, ["top"] = top, ["height"] = height }.ToJsonString();

    public static string Showing(bool on) => new JsonObject { ["cmd"] = "showing", ["on"] = on }.ToJsonString();

    public static string Open(string id) => new JsonObject { ["cmd"] = "open", ["id"] = id }.ToJsonString();
}

/// <summary>What Acervo asked for last. Pure: the self test feeds it lines.</summary>
internal sealed class AcervoBarState
{
    public bool Show { get; private set; }
    public IReadOnlyList<BarGame> Games { get; private set; } = Array.Empty<BarGame>();

    /// <summary>Takes one line; true when the bar changed (what it shows or whether it shows).</summary>
    public bool Feed(string line)
    {
        JsonNode? n;
        try { n = JsonNode.Parse(line); }
        catch (System.Text.Json.JsonException) { return false; }
        if (n is not JsonObject o || Str(o, "type") != "bar") return false;
        bool show = o["show"] is JsonValue v && v.TryGetValue(out bool b) && b;
        var games = new List<BarGame>();
        if (o["games"] is JsonArray arr)
            foreach (var g in arr)
            {
                if (g is not JsonObject go) continue;
                string id = Str(go, "id");
                if (id.Length == 0) continue;
                games.Add(new BarGame(id, Str(go, "name"), Str(go, "image"), ParseColor(Str(go, "color")),
                    Bool(go, "current"), Bool(go, "playing")));
                if (games.Count == AcervoProtocol.MaxGames) break;
            }
        bool changed = show != Show || !Same(games, Games);
        Show = show;
        Games = games;
        return changed;
    }

    public void Reset()
    {
        Show = false;
        Games = Array.Empty<BarGame>();
    }

    private static bool Same(IReadOnlyList<BarGame> a, IReadOnlyList<BarGame> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    private static string Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : "";
    private static bool Bool(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out bool b) && b;

    /// <summary>`#rrggbb`; anything else is a quiet gray.</summary>
    public static Vortice.Mathematics.Color4 ParseColor(string s)
    {
        if (s.Length == 7 && s[0] == '#'
            && int.TryParse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return new Vortice.Mathematics.Color4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        return new Vortice.Mathematics.Color4(0.36f, 0.38f, 0.44f, 1f);
    }

    /// <summary>The letters shown when a game has no picture (the same rule as Acervo: first letters of two words).</summary>
    public static string Initials(string name)
    {
        var words = name.Split(new[] { ' ', ':', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "?";
        string a = words[0][..1];
        string b = words.Length > 1 && char.IsLetterOrDigit(words[1][0]) ? words[1][..1] : "";
        return (a + b).ToUpperInvariant();
    }
}
