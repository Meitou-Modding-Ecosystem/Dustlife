// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Text.Json;

namespace Dustlife.Game;

/// <summary>
/// <c>dustlife.rules.json</c>: <see cref="DustlifeRules"/> for a mod without code. A mod puts the file beside its <c>.mod</c> file; while
/// that mod is in the load order Dustlife reads it each time it builds its war, and the log says what it took from it. The same five
/// rules, by record id:
/// <code>
/// {
///   "allow":   ["18891-rebirth.mod"],
///   "forbid":  ["42257-rebirth.mod"],
///   "feuds":   [["18891-rebirth.mod", "1083-gamedata.base"]],
///   "squads":  { "18891-rebirth.mod": "12345-MyMod.mod" },
///   "mainWar": ["18891-rebirth.mod"]
/// }
/// </code>
/// Every part may be left out. A file that is not JSON, or too big, is refused whole; a wrong entry is skipped and named. Nothing in a
/// file can do more than the five rules, and a file is only read, never written.
/// </summary>
public static class RulesFile
{
    public const string FileName = "dustlife.rules.json";
    public const int MaxBytes = 64 * 1024;
    const int MaxEntries = 500;

    static bool Ok(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 200;

    /// <summary>
    /// Adds the rules of one file's text to <paramref name="into"/> and returns one line for the log. <paramref name="mod"/> names the file's
    /// mod in that line.
    /// </summary>
    internal static string Apply(string mod, string text, DustlifeRules.Snapshot into)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 8 }); }
        catch (JsonException e) { return $"rules file of {mod}: not read, it is not valid JSON ({e.Message})"; }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return $"rules file of {mod}: not read, it must be one JSON object";
            int took = 0, skipped = 0;
            var unknown = new List<string>();
            IEnumerable<string> Strings(JsonElement list)
            {
                if (list.ValueKind != JsonValueKind.Array) { skipped++; yield break; }
                foreach (var e in list.EnumerateArray().Take(MaxEntries))
                    if (e.ValueKind == JsonValueKind.String && Ok(e.GetString())) yield return e.GetString()!;
                    else skipped++;
            }

            foreach (var part in doc.RootElement.EnumerateObject())
            {
                switch (part.Name)
                {
                    case "allow":
                        foreach (string f in Strings(part.Value)) { into.Allowed.Add(f); took++; }
                        break;
                    case "forbid":
                        foreach (string f in Strings(part.Value)) { into.Forbidden.Add(f); took++; }
                        break;
                    case "mainWar":
                        foreach (string f in Strings(part.Value)) { into.MainWar.Add(f); took++; }
                        break;
                    case "feuds":
                        if (part.Value.ValueKind != JsonValueKind.Array) { skipped++; break; }
                        foreach (var pair in part.Value.EnumerateArray().Take(MaxEntries))
                        {
                            var two = pair.ValueKind == JsonValueKind.Array ? pair.EnumerateArray().Take(3).ToList() : [];
                            if (two.Count == 2 && two.All(x => x.ValueKind == JsonValueKind.String) && Ok(two[0].GetString()) && Ok(two[1].GetString())
                                && two[0].GetString() != two[1].GetString())
                            {
                                string a = two[0].GetString()!, b = two[1].GetString()!;
                                into.Feuds.Add(string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a));
                                took++;
                            }
                            else skipped++;
                        }

                        break;
                    case "squads":
                        if (part.Value.ValueKind != JsonValueKind.Object) { skipped++; break; }
                        foreach (var s in part.Value.EnumerateObject().Take(MaxEntries))
                            if (Ok(s.Name) && s.Value.ValueKind == JsonValueKind.String && Ok(s.Value.GetString())) { into.Squads[s.Name] = s.Value.GetString()!; took++; }
                            else skipped++;
                        break;
                    default:
                        if (!part.Name.StartsWith('_')) unknown.Add(part.Name);     // "_comment" and the like are a mod author's notes
                        break;
                }
            }

            return $"rules file of {mod}: {took} rules taken"
                + (skipped > 0 ? $", {skipped} wrong entries skipped" : "")
                + (unknown.Count > 0 ? $", unknown parts ignored: {string.Join(", ", unknown.Take(8))} (known: allow, forbid, feuds, squads, mainWar)" : "");
        }
    }

    /// <summary>
    /// Reads the rules file beside each of <paramref name="mods"/> (name, path of its <c>.mod</c> file), in load order, into
    /// <paramref name="into"/>; a line for the log per file found. A file that cannot be opened is named and left out.
    /// </summary>
    internal static List<string> ReadAll(IEnumerable<(string Name, string Path)> mods, DustlifeRules.Snapshot into)
    {
        var notes = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, path) in mods)
        {
            try
            {
                if (Path.GetDirectoryName(path) is not { Length: > 0 } dir) continue;
                string file = Path.Combine(dir, FileName);
                if (!seen.Add(Path.GetFullPath(file)) || !File.Exists(file)) continue;     // two .mod files in one folder share one file
                if (new FileInfo(file).Length > MaxBytes) { notes.Add($"rules file of {name}: not read, it is over {MaxBytes / 1024} KB"); continue; }
                notes.Add(Apply(name, File.ReadAllText(file), into));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                notes.Add($"rules file of {name}: not read ({e.Message})");
            }
        }

        return notes;
    }
}
