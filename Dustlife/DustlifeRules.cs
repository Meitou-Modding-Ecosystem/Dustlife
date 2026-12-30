// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
namespace Dustlife;

/// <summary>
/// Dustlife's rules for other Meitou mods (version 1): a public static class found by reflection, like <see cref="DustlifeApi"/>, so a mod
/// needs no reference to Dustlife. A mod calls it while it loads (before a world starts); the calls are kept for the session and read
/// each time Dustlife builds its war (a new game or a load), so a call made later counts from the next one. Factions and squads go by
/// their record ids (<c>"18891-rebirth.mod"</c>). Every method is safe to call at any time and never throws.
/// <para>What a mod can change:</para>
/// <list type="bullet">
/// <item><see cref="Allow"/>: this faction may feud and raid even where Dustlife's own rules would keep it home (it has no squad that
/// leaves its town, or Dustlife holds it back by hand). With the setting "Feuds from the game's data" on.</item>
/// <item><see cref="Forbid"/>: this faction takes no part in feuds or raids.</item>
/// <item><see cref="AddFeud"/>: treat two factions as named enemies for the feud and raid rules. They still only fight while the game's
/// own relations say hostile, so the mod's data must make them enemies too.</item>
/// <item><see cref="SetSquad"/>: the squad record a faction's bands become near the player.</item>
/// <item><see cref="JoinMainWar"/>: this faction fights in the main war beside the big five: it can take towns and keep them (the way to
/// let a small faction win on the map). It needs a place to start from.</item>
/// </list>
/// </summary>
public static class DustlifeRules
{
    public const int Version = 1;

    static readonly object Gate = new();
    static readonly HashSet<string> Allowed = new(StringComparer.Ordinal), Forbidden = new(StringComparer.Ordinal), MainWar = new(StringComparer.Ordinal);
    static readonly HashSet<(string, string)> Feuds = [];
    static readonly Dictionary<string, string> Squads = new(StringComparer.Ordinal);
    static long s_changes;

    /// <summary>Rises with every change: a mod can tell whether its rules are in.</summary>
    public static long Changes { get { lock (Gate) return s_changes; } }

    static bool Ok(string? s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 200;

    public static bool Allow(string faction) => Change(faction, () => { Forbidden.Remove(faction); return Allowed.Add(faction); });

    public static bool Forbid(string faction) => Change(faction, () => { Allowed.Remove(faction); return Forbidden.Add(faction); });

    public static bool JoinMainWar(string faction) => Change(faction, () => MainWar.Add(faction));

    public static bool AddFeud(string factionA, string factionB) =>
        Ok(factionB) && factionA != factionB && Change(factionA, () => Feuds.Add(string.CompareOrdinal(factionA, factionB) < 0 ? (factionA, factionB) : (factionB, factionA)));

    public static bool SetSquad(string faction, string squadRecord) =>
        Ok(squadRecord) && Change(faction, () => { bool same = Squads.TryGetValue(faction, out string? old) && old == squadRecord; Squads[faction] = squadRecord; return !same; });

    /// <summary>Forgets every rule (a mod that is switched off, or a test).</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            Allowed.Clear();
            Forbidden.Clear();
            MainWar.Clear();
            Feuds.Clear();
            Squads.Clear();
            s_changes++;
        }
    }

    static bool Change(string? faction, Func<bool> change)
    {
        if (!Ok(faction)) return false;
        lock (Gate)
        {
            bool changed = change();
            if (changed) s_changes++;
            return changed;
        }
    }

    /// <summary>The rules as they stand, copied: what one build of the war uses.</summary>
    internal sealed record Snapshot(HashSet<string> Allowed, HashSet<string> Forbidden, HashSet<string> MainWar, HashSet<(string A, string B)> Feuds, Dictionary<string, string> Squads)
    {
        public bool Any => Allowed.Count + Forbidden.Count + MainWar.Count + Feuds.Count + Squads.Count > 0;
        public bool Feud(string a, string b) => Feuds.Contains(string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a));
        public string Text() => $"{Allowed.Count} allowed ({string.Join(", ", Allowed.Order())}), {Forbidden.Count} forbidden ({string.Join(", ", Forbidden.Order())}), "
            + $"{MainWar.Count} in the main war ({string.Join(", ", MainWar.Order())}), {Feuds.Count} added feuds, {Squads.Count} squads set";
    }

    internal static Snapshot Read()
    {
        lock (Gate) return new([.. Allowed], [.. Forbidden], [.. MainWar], [.. Feuds], new(Squads));
    }
}
