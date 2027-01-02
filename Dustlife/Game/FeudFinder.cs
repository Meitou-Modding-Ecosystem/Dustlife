// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>
/// The minor wars and raid rules this world runs, hand-listed (<see cref="MinorTheatres.All"/>, <see cref="RaidRules.Config"/>) or read
/// from the game's data (<see cref="FeudFinder"/>): one place for the system, the squads, the test commands and the log to ask. It does
/// nothing itself and is not saved: the same data and settings give the same list at every start.
/// </summary>
public sealed class FeudState(IReadOnlyList<MinorTheatre> theatres, IReadOnlyList<string> notes, bool fromData) : IModule
{
    public const string ModuleName = "feuds";
    public string Name => ModuleName;
    public IReadOnlyList<MinorTheatre> Theatres { get; private set; } = theatres;
    public IReadOnlyList<string> Notes { get; } = notes;
    public bool FromData { get; } = fromData;

    internal void ReplaceTheatres(IReadOnlyList<MinorTheatre> theatres) => Theatres = theatres;

    public static FeudState? Of(World w) => w.GetModule(ModuleName) as FeudState;

    /// <summary>The minor wars of this world; none when the setting is off.</summary>
    public static IReadOnlyList<MinorTheatre> TheatresOf(World w) => Of(w)?.Theatres ?? MinorTheatres.All;   // a world built by hand (tests): the hand-made list
}

/// <summary>What <see cref="FeudFinder"/> found: the minor wars, the raid rules, and a line for each choice it made (for the log).</summary>
public sealed record FeudPlan(List<MinorTheatre> Theatres, List<RaidRule> Raids, List<string> Notes);

/// <summary>
/// The minor wars and raids read from the game's own data (setting "Feuds from the game's data"), so a faction or town an overhaul mod
/// adds is found without Dustlife knowing its name (user, 2026-12-27). It adds no hostility: two factions are enemies here only when the
/// loaded records name them so (the caller's <c>named</c>: an entry in a faction's own relations at -90 or lower, see
/// <see cref="GameSource.NamedEnemies"/>; a faction's default dislike of strangers does not count, or every ruin's guardians would be at
/// war with the map).
/// <list type="bullet">
/// <item>Two minor factions that are named enemies and hold places within <see cref="Options.FeudRange"/> of each other feud. Feuds that
/// are fought near each other (within <see cref="Options.ClusterRange"/>) are one minor war (<see cref="MinorTheatre"/>): its circle
/// covers the places they fight over, each faction's home (its best place there) is never taken, and no two circles overlap (the smaller
/// war gives way).</item>
/// <item>A minor faction that is a named enemy of a major one, with a place of it within <see cref="Options.RaidRange"/>, raids it
/// (<see cref="RaidRule"/>: hit and leave, never hold; farms and outposts before towns).</item>
/// </list>
/// A major faction is one the main war runs; a minor one holds at least one place and is not fauna, not the player's, and not in
/// <see cref="Options.Skip"/>. Places inside a <see cref="Options.LeaveOut"/> circle (the Swamp, which has rules of its own) count for
/// nobody. The result depends only on the world and the relations, in a fixed order, so the same data gives the same wars and names.
/// </summary>
public static class FeudFinder
{
    public sealed class Options
    {
        /// <summary>The main war's factions, by key.</summary>
        public List<string> Majors = [];
        /// <summary>Factions that take no part (the user's "no": the Holy Nation Outlaws lie low).</summary>
        public List<string> Skip = [];
        public List<(Vector2 Center, float Radius)> LeaveOut = [];
        public float FeudRange = 40000;
        /// <summary>Feuds whose battlegrounds are this near each other are one war.</summary>
        public float ClusterRange = 40000;
        public float RaidRange = 26000;
        /// <summary>A minor war's circle is never wider than this; places further from its centre stay out of it.</summary>
        public float MaxRadius = 70000;
        public float Pace = MinorTheatres.Pace;
        public float RaidEveryHours = 120;
        /// <summary>
        /// Whether a faction can field fighters away from home (by key). One that cannot neither feuds nor raids: Mongrel hates the Holy
        /// Nation from behind its walls. Null: every faction can.
        /// </summary>
        public Func<string, bool>? CanField;
        /// <summary>Rules by hand for a raider the finder found (the Flotsam Ninjas' Rebirth), by faction key: applied to its rule.</summary>
        public Dictionary<string, Action<RaidRule>> Tune = [];
    }

    static int KindRank(PlaceKind k) => k == PlaceKind.Base ? 0 : k == PlaceKind.Resource ? 1 : 2;

    /// <summary>The kind, resource and cap a placed town has in the loaded data, before a theatre sets its seats.</summary>
    internal readonly record struct PlaceTier(PlaceKind Kind, int Resource, int Cap);

    /// <summary>
    /// The best current home seat of a faction inside a circle: a town before a farm before an outpost, bigger first, and a unique
    /// name before a shared one. Uses place keys at the caller; the result is never a dead ruin.
    /// </summary>
    public static Place? PickHome(World w, int faction, Vector2 center, float radius, IEnumerable<Place>? pool = null) =>
        PickHome(w, faction, center, radius, pool, tiers: null);

    internal static Place? PickHome(World w, int faction, Vector2 center, float radius, IEnumerable<Place>? pool,
        IReadOnlyDictionary<string, PlaceTier>? tiers)
    {
        var held = (pool ?? w.Places).Where(p => p.Owner == faction && !p.PlayerOwned && !p.Locked && p.Active && p.Kind != PlaceKind.Lair
            && !p.Ruin && Vector2.Distance(p.Pos, center) <= radius);
        PlaceTier TierOf(Place p) => tiers != null && tiers.TryGetValue(p.Key, out var t) ? t : new PlaceTier(p.Kind, p.Resource, p.Cap);
        return held
            .OrderBy(p => w.Places.Count(q => q.Name == p.Name) > 1 ? 1 : 0)
            .ThenBy(p => KindRank(TierOf(p).Kind)).ThenByDescending(p => TierOf(p).Cap).ThenByDescending(p => TierOf(p).Resource)
            .ThenBy(p => p.Id).FirstOrDefault();
    }

    public static FeudPlan Find(World w, Func<int, int, bool> named, Options o)
    {
        var notes = new List<string>();
        bool Usable(Place p) => p.Owner >= 0 && !p.PlayerOwned && !p.Locked && p.Active && p.Kind != PlaceKind.Lair && !p.Ruin
            && !o.LeaveOut.Any(c => Vector2.Distance(p.Pos, c.Center) <= c.Radius);
        var held = w.Places.Where(Usable).GroupBy(p => p.Owner).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Id).ToList());
        bool Major(int f) => o.Majors.Contains(w.Factions[f].Key);
        bool Minor(int f) => held.ContainsKey(f) && !w.Factions[f].Fauna && w.Factions[f].Enabled && !Major(f) && !o.Skip.Contains(w.Factions[f].Key);
        foreach (int f in held.Keys.Where(Minor).OrderBy(f => w.Factions[f].Key, StringComparer.Ordinal).ToList())
        {
            if (o.CanField == null || o.CanField(w.Factions[f].Key)) continue;
            if (held.Keys.Any(e => e != f && (named(f, e) || named(e, f)))) notes.Add($"stays home: {w.Factions[f].Name} has named enemies but no squad that leaves its town");
            held.Remove(f);
        }

        bool Enemies(int a, int b) => a != b && (named(a, b) || named(b, a));

        var minors = held.Keys.Where(Minor).OrderBy(f => w.Factions[f].Key, StringComparer.Ordinal).ToList();

        // ---- feuds between minors: each has a battleground (between the two nearest places), and battlegrounds near each other are one war
        var edges = new List<(int A, int B, Vector2 At)>();
        for (int i = 0; i < minors.Count; i++)
            for (int j = i + 1; j < minors.Count; j++)
            {
                if (!Enemies(minors[i], minors[j])) continue;
                var (pa, pb) = held[minors[i]].SelectMany(p => held[minors[j]].Select(q => (p, q))).MinBy(x => Vector2.DistanceSquared(x.p.Pos, x.q.Pos));
                float gap = Vector2.Distance(pa.Pos, pb.Pos);
                if (gap <= o.FeudRange) edges.Add((minors[i], minors[j], (pa.Pos + pb.Pos) / 2));
                else if (gap <= o.FeudRange * 2) notes.Add($"named enemies out of reach: {w.Factions[minors[i]].Name} / {w.Factions[minors[j]].Name}, {gap:0} apart ({pa.Name} to {pb.Name})");
            }

        int[] cluster = [.. Enumerable.Range(0, edges.Count)];
        int Root(int e) { while (cluster[e] != e) e = cluster[e] = cluster[cluster[e]]; return e; }
        for (int i = 0; i < edges.Count; i++)
            for (int j = i + 1; j < edges.Count; j++)
            {
                bool shared = edges[i].A == edges[j].A || edges[i].A == edges[j].B || edges[i].B == edges[j].A || edges[i].B == edges[j].B;
                // feuds fought near each other are one war; so are two feuds of the same faction a little further apart (one side fights both)
                if (Vector2.Distance(edges[i].At, edges[j].At) <= o.ClusterRange * (shared ? 1.75f : 1)) cluster[Root(i)] = Root(j);
            }

        (List<int> Factions, List<Place> Ground, Vector2 Centre, float Radius, List<(int A, int B, Vector2 At)> Feuds)? War(List<(int A, int B, Vector2 At)> feuds)
        {
            var comp = feuds.SelectMany(e => new[] { e.A, e.B }).Distinct().OrderBy(f => w.Factions[f].Key, StringComparer.Ordinal).ToList();
            var middle = new Vector2(feuds.Average(e => e.At.X), feuds.Average(e => e.At.Y));
            // the ground they fight over: each one's places within reach of an enemy's place in this war, near its battlegrounds
            var ground = comp.SelectMany(f => held[f].Where(p => Vector2.Distance(p.Pos, middle) <= o.MaxRadius
                && feuds.Any(e => (e.A == f || e.B == f) && held[e.A == f ? e.B : e.A].Any(q => Vector2.Distance(p.Pos, q.Pos) <= o.FeudRange * 1.5f)))).ToList();
            if (ground.Count == 0) return null;
            var centre = new Vector2(ground.Average(p => p.Pos.X), ground.Average(p => p.Pos.Y));
            return (comp, ground, centre, MathF.Min(o.MaxRadius, ground.Max(p => Vector2.Distance(p.Pos, centre)) + 3000), feuds);
        }

        var found = Enumerable.Range(0, edges.Count).GroupBy(Root).OrderBy(g => g.Key).Select(g => War([.. g.Select(e => edges[e])])).Where(x => x != null).Select(x => x!.Value).ToList();
        // two wars that share a faction and whose circles overlap are one war (the Cannibals fight Deadcat and the Cannibal Hunters on the same ground)
        for (bool merged = true; merged;)
        {
            merged = false;
            for (int i = 0; i < found.Count && !merged; i++)
                for (int j = i + 1; j < found.Count && !merged; j++)
                {
                    if (!found[i].Factions.Intersect(found[j].Factions).Any()
                        || Vector2.Distance(found[i].Centre, found[j].Centre) > found[i].Radius + found[j].Radius) continue;
                    if (War([.. found[i].Feuds, .. found[j].Feuds]) is not { } one) continue;
                    found[i] = one;
                    found.RemoveAt(j);
                    merged = true;
                }
        }

        var theatres = new List<MinorTheatre>();
        foreach (var t in found.OrderByDescending(t => t.Ground.Count).ThenBy(t => w.Factions[t.Factions[0]].Key, StringComparer.Ordinal))
        {
            var (comp, _, centre, radius, feuds) = t;
            foreach (var other in theatres)   // no two wars over the same ground: the smaller one gives way
                radius = MathF.Min(radius, Vector2.Distance(centre, other.Center) - other.Radius - 1000);
            var inside = comp.Where(f => held[f].Any(p => Vector2.Distance(p.Pos, centre) <= radius)
                && feuds.Any(e => (e.A == f || e.B == f) && held[e.A == f ? e.B : e.A].Any(q => Vector2.Distance(q.Pos, centre) <= radius))).ToList();
            if (radius <= 0 || inside.Count < 2)
            {
                notes.Add($"no war for {string.Join(", ", comp.Select(f => w.Factions[f].Name))}: its ground lies inside another war's circle");
                continue;
            }

            var homes = new List<string>();
            var homeKeys = new List<string>();
            foreach (int f in inside)
            {
                // its home: a town before a farm before an outpost, the bigger first, and a name no other place shares when it has one
                // (Homes stays a readable name list; HomeKeys is what the war protects, so a later rename cannot expose it)
                var home = PickHome(w, f, centre, radius, held[f])!;
                homes.Add(home.Name);
                homeKeys.Add(home.Key);
            }

            string name = "feud." + new string([.. w.Factions[inside[0]].Key.Where(char.IsAsciiLetterOrDigit)]).ToLowerInvariant();
            if (theatres.Any(x => x.Name == name)) name += "." + theatres.Count;
            theatres.Add(new MinorTheatre(name, centre, radius, [.. inside.Select(f => w.Factions[f].Key)], o.Pace, [.. homes.Distinct()])
            {
                HomeKeys = [.. homeKeys.Distinct()],
            });
            notes.Add($"{name}: {string.Join(", ", inside.Select(f => $"{w.Factions[f].Name} ({held[f].Count(p => Vector2.Distance(p.Pos, centre) <= radius)})"))}; centre ({centre.X:0}, {centre.Y:0}), radius {radius:0}; homes {string.Join(", ", homes.Distinct())}; "
                + $"feuds {string.Join(", ", feuds.Where(e => inside.Contains(e.A) && inside.Contains(e.B)).Select(e => $"{w.Factions[e.A].Name} / {w.Factions[e.B].Name}"))}");
        }

        // ---- raids of a minor on a major
        var majors = held.Keys.Where(f => Major(f) && !w.Factions[f].Fauna).OrderBy(f => w.Factions[f].Key, StringComparer.Ordinal).ToList();
        var raids = new List<RaidRule>();
        foreach (int m in minors)
        {
            // the raider's own records name the target
            var targets = majors.Where(big => named(m, big)).SelectMany(big => held[big]).Where(q => held[m].Any(p => Vector2.Distance(p.Pos, q.Pos) <= o.RaidRange)).ToList();
            if (targets.Count == 0) continue;
            var rule = new RaidRule
            {
                Faction = w.Factions[m].Key, Enemies = [.. targets.Select(q => w.Factions[q.Owner].Key).Distinct().OrderBy(k => k, StringComparer.Ordinal)],
                Range = o.RaidRange, EveryHours = o.RaidEveryHours, PartySize = 1, StayHours = 3,
                NoBases = targets.Any(q => q.Kind != PlaceKind.Base),          // farms, mines and outposts when there are any in reach; else the towns
            };
            if (o.Tune.TryGetValue(rule.Faction, out var tune)) tune(rule);
            raids.Add(rule);
            notes.Add($"raids: {w.Factions[m].Name} at {string.Join(", ", rule.Enemies.Select(k => w.Factions[w.FindFaction(k)].Name))}: "
                + $"{string.Join(", ", targets.Where(q => !rule.NoBases || q.Kind != PlaceKind.Base).Select(q => q.Name).Distinct().Take(8))}"
                + (rule.NoBases ? " (never a town)" : ""));
        }

        return new FeudPlan(theatres, raids, notes);
    }

    /// <summary>The options for the game: the main war's factions, the user's exclusions, the Swamp left to its own rules.</summary>
    public static Options ForGame(IEnumerable<string> majors) => new()
    {
        Majors = [.. majors],
        Skip = [HolyNationOutlaws],
        LeaveOut = [(SwampTheatre.Center, SwampTheatre.Radius)],
        Tune =
        {
            // the Flotsam Ninjas go for Rebirth first, two bands, and a raid that beats its guards frees prisoners (user, 2026-12-27)
            [RaidRules.FlotsamNinjas] = r =>
            {
                r.Prefer = ["Rebirth", RaidRules.RebirthPlaceKey];
                r.FreesAt = ["Rebirth", RaidRules.RebirthPlaceKey];
                r.PartySize = 2;
                r.EveryHours = 96;
            },
            [RaidRules.BandOfBones] = r => r.Never = ["Admag", RaidRules.AdmagPlaceKey],
        },
    };

    /// <summary>
    /// Mongrel: its records name the Holy Nation an enemy and the Holy Mines are in its reach, but every squad it has lives in the town
    /// (<see cref="Options.CanField"/>), so it stays home unless another mod allows it (<see cref="DustlifeRules.Allow"/>).
    /// </summary>
    public const string Mongrel = "18891-rebirth.mod";

    /// <summary>The Holy Nation Outlaws lie low and hold their foothold at the Hub: no feud, no raids (user, 2026-12-27).</summary>
    public const string HolyNationOutlaws = "42022-rebirth.mod";
}
