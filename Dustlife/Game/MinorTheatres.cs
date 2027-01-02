// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>
/// One feud between minor factions: a small war of its own inside a circle, run by the reference's fast rules
/// (<see cref="Lore.ReferenceWar"/>) for the named factions only, beside the main war and out of its way. Who fights whom is the game's
/// own relations: a theatre lists only factions the game's records name as enemies of each other (user, 2026-12-26: "who minor factions
/// go after has to really make a lot more sense"), so nothing here adds a hostility. <c>Homes</c>: the places nobody takes, each
/// faction's home seat by the game's name for it.
/// </summary>
public sealed record MinorTheatre(string Name, Vector2 Center, float Radius, string[] Factions, float Pace, string[] Homes)
{
    /// <summary>The protected home seats by place key when the world was loaded. Empty: fall back to <see cref="Homes"/>.</summary>
    public string[] HomeKeys { get; init; } = [];

    /// <summary>
    /// Resolves this theatre's protected home seats against a loaded world, so a renamed or replaced home is still the real seat.
    /// Keeps any already-resolved keys; otherwise picks one current home per faction inside the circle.
    /// </summary>
    public MinorTheatre ResolveHomes(World w) => ResolveHomes(w, force: false, tiers: null);

    internal MinorTheatre ResolveHomes(World w, bool force, IReadOnlyDictionary<string, FeudFinder.PlaceTier>? tiers = null)
    {
        if (!force && HomeKeys.Length > 0) return this;
        var keys = new List<string>();
        foreach (string faction in Factions)
        {
            int fi = w.FindFaction(faction);
            if (fi < 0) continue;
            if (FeudFinder.PickHome(w, fi, Center, Radius, null, tiers) is { } home) keys.Add(home.Key);
        }

        string[] next = keys.Count == 0 ? [] : keys.Distinct().ToArray();
        return next.AsSpan().SequenceEqual(HomeKeys) ? this : this with { HomeKeys = next };
    }

    /// <summary>Puts this theatre's protected homes (its resolved keys, else its declared names) into its war's doctrines.</summary>
    internal void ApplyHomeDoctrine(WarfareConfig cfg)
    {
        var homes = HomeKeys.Length > 0 ? HomeKeys : Homes;
        foreach (var d in cfg.Doctrines) d.Never = [.. homes];
    }

    /// <summary>The theatre's war: the reference's rules and timers times <see cref="Pace"/>, its circle, its factions.</summary>
    public WarfareConfig War(float pace = 0)
    {
        var cfg = Lore.ReferenceWar(pace > 0 ? pace : Pace);
        cfg.Name = Name;
        cfg.Scoped = true;
        cfg.Center = Center;
        cfg.Radius = Radius;
        cfg.FactionKeys = [.. Factions];
        // a faction's home seat is never taken: no feud ends with one side gone (the Skeleton Bandits' one base fell for good in 7 of 20
        // runs without it), so every side can always come back
        // and only the feud's own ground is fought over: the first game run (2026-12-26) had the Crab Raiders marching on the Tower of
        // Spiders and the Skin Bandits on an Old Empire outpost, ruins inside the circle that are nobody's in this feud
        var homes = HomeKeys.Length > 0 ? HomeKeys : Homes;
        cfg.Doctrines = [.. Factions.Select(f => new Doctrine { Faction = f, Never = [.. homes], Enemies = [.. Factions.Where(o => o != f)] })];
        return cfg;
    }

    public bool Holds(Vector2 at) => Vector2.Distance(at, Center) <= Radius;

    /// <summary>
    /// Sets the ground on a world not yet started: every place inside the circle held by one of the theatre's factions becomes that
    /// faction's seat (it raises crews of two, not armies). Places of anyone else are left alone, and so are factions the map lacks.
    /// Returns how many places it set.
    /// </summary>
    public int Apply(World w)
    {
        var mine = Factions.Select(w.FindFaction).Where(f => f >= 0).ToHashSet();
        int set = 0;
        foreach (var p in w.Places)
        {
            if (!Holds(p.Pos) || !mine.Contains(p.Owner) || p.PlayerOwned || p.Ruin) continue;
            p.Kind = PlaceKind.Base;
            p.Resource = 1;
            p.Cap = 2;
            set++;
        }

        return set;
    }
}

/// <summary>The minor wars (setting "Minor faction wars"). The Swamp's gang war is older and has rules of its own (<see cref="SwampTheatre"/>).</summary>
public static class MinorTheatres
{
    public const string Reavers = "62805-rebirth.mod", SkeletonBandits = "62792-rebirth.mod", CrabRaiders = "62806-rebirth.mod",
        SkinBandits = "63028-Dialogue.mod", Deadcat = "513-gamedata.base", CannibalHunters = "16855-gamedata.base", Cannibals = "518-gamedata.base";

    /// <summary>
    /// The reference's timers times this. Balance runs (20 seeds, 90 days, both wars): about one fight a day in each, five places changing
    /// hands in the first month and one or two after, nobody wiped out, the main war's Bast front where it was.
    /// </summary>
    public const float Pace = 96;   // 24 until 0.14.0: with room under the band cap that gave 24 takings a month per war (20 seeds); 96 gives 6 to 9

    /// <summary>
    /// The south-east: the Reavers against the Skeleton Bandits, the Crab Raiders and the Skin Bandits, and the Crab Raiders against the
    /// Skeleton Bandits (each pair -100 in the game's records). The circle holds the Reaver camps and Ark, Iron HQ, the Crab villages and
    /// the Skinhouses.
    /// </summary>
    public static readonly MinorTheatre SouthEast = new("front.southeast", new(100000, 55000), 65000,
        [Reavers, SkeletonBandits, CrabRaiders, SkinBandits], Pace, ["Ark", "Iron HQ", "Crab Town", "Skinhouse HQ"]);

    /// <summary>
    /// The cannibal north: Deadcat and the Cannibal Hunters against the Cannibals (both name them -100; they are not each other's enemies).
    /// The circle holds the cannibal villages of the plains, Deadcat's northern villages, the hunters' camps and the Bastion; the far
    /// cannibal camps of the west and Deadcat's gatherer villages are outside it.
    /// </summary>
    public static readonly MinorTheatre CannibalNorth = new("front.cannibalnorth", new(-30000, -108000), 50000,
        [Deadcat, CannibalHunters, Cannibals], Pace, ["Old Village", "The Bastion", "Cannibal Capital"]);

    public static readonly MinorTheatre[] All = [SouthEast, CannibalNorth];

    /// <summary>
    /// The squads a minor war's crews become near the player, by faction: the game's own patrol of each, by record (the squad picker for
    /// modded factions finds none for five of the seven: their squads are residents and town guards). Deadcat has no patrol of its own in
    /// the data and takes what the picker finds.
    /// </summary>
    public static readonly Dictionary<string, string> Patrols = new()
    {
        [Reavers] = "65261-rebirth.mod",            // reaver patrol
        [SkeletonBandits] = "62809-rebirth.mod",    // Skeleton bandits patrol
        [CrabRaiders] = "62828-rebirth.mod",        // Crab raiders patrol
        [SkinBandits] = "64356-rebirth.mod",        // skin bandit patrol
        [CannibalHunters] = "63888-rebirth.mod",    // cannibal hunter patrol
        [Cannibals] = "2605-gamedata.base",         // Cannibal raid 1
    };
}
