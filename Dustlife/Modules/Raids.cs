// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;

namespace Dustlife.Modules;

/// <summary>
/// One faction's raids: who it raids, how far from its own places, how often, with how many bands and for how long.
/// </summary>
public sealed class RaidRule
{
    public string Faction = "";
    /// <summary>Faction keys. Only their places are raided, and only while the game's relations say hostile.</summary>
    public List<string> Enemies = [];
    /// <summary>A target is at most this far (straight line) from one of the raiders' own places.</summary>
    public float Range = 30000;
    /// <summary>One raid per this many hours (0.75 to 1.25 times it), and never a second while one is out.</summary>
    public float EveryHours = 48;
    /// <summary>Bands per raid, 1 to 3.</summary>
    public int PartySize = 1;
    /// <summary>How long the raiders stay at the place before they go home.</summary>
    public float StayHours = 3;
    /// <summary>Places never raided, by place key or the game's name.</summary>
    public List<string> Never = [];
    /// <summary>Places the raiders go for first when they are in reach (the raid's cause), by place key or the game's name.</summary>
    public List<string> Prefer = [];
    /// <summary>Never a town or fortress; farms, mines and outposts are fair game.</summary>
    public bool NoBases;
    /// <summary>Places where a raid that beat the defenders frees a few of the prisoners held there, by place key or the game's name.</summary>
    public List<string> FreesAt = [];
}

public sealed class RaidsConfig
{
    /// <summary>The module name: also the band owner tag and the save tag.</summary>
    public string Name = "raids";
    public List<RaidRule> Rules = [];
    /// <summary>
    /// A raid band older than this is taken off the map: a raid is a day out, a few hours there and a day back. This holds for a party the
    /// game runs as a real squad too. In the 100-day run of 2026-12-27 a Flotsam party's last man was taken prisoner in Rebirth on day 6;
    /// the party never came home, so the Flotsam Ninjas sent no raid for the next 95 days ("last raid still out").
    /// </summary>
    public float MaxAgeHours = 96;
}

/// <summary>
/// Raids: hit and leave, never hold (user, 2026-12-27). A raiding faction sends a small party from its nearest place at an enemy place in
/// reach; the party fights whoever defends it, stays a few hours and walks home, where it is taken off the map. A raid never changes who
/// holds a place: the party is its own (owner tag <see cref="RaidsConfig.Name"/>), it never besieges (so no war's siege clock starts), and
/// no war counts its bands when it settles who holds what. Its bands are raised for the raid and cost no budget; one raid per rule at a
/// time and the pace are the caps.
/// </summary>
public sealed class Raids(RaidsConfig cfg) : IModule, ISavedModule
{
    public RaidsConfig Cfg { get; } = cfg;

    /// <summary>When each rule's next raid may set out, by the raiders' faction key.</summary>
    public Dictionary<string, double> Next { get; } = [];

    /// <summary>Rule counters (a rule that never counts is a failed test).</summary>
    public long Sent, Fights, Arrived, Sacked, Left, Freed, NoTarget, StillOut, NearPlayer, NoRoom, Strays;

    readonly Dictionary<long, double> _told = [];          // (faction, place) -> when its raid's end was told (one line per raid, not per band)

    public string Name => Cfg.Name;

    public static Raids? Of(World w) => w.Modules.OfType<Raids>().FirstOrDefault();

    bool Mine(Band b) => b.Owner == Cfg.Name;

    public void Save(BinaryWriter w)
    {
        w.Write(Next.Count);
        foreach (var (k, v) in Next.OrderBy(x => x.Key, StringComparer.Ordinal)) { w.Write(k); w.Write(v); }
        foreach (long c in new[] { Sent, Arrived, Sacked, Left, Freed }) w.Write(c);
    }

    public Action Load(BinaryReader r, SaveMap map)
    {
        int n = WorldSave.Count(r);
        var rows = new List<(string, double)>();
        for (int i = 0; i < n; i++) rows.Add((r.ReadString(), WorldSave.FinD(r)));
        long[] c = new long[5];
        for (int i = 0; i < c.Length; i++) c[i] = Math.Max(0, r.ReadInt64());
        return () =>
        {
            Next.Clear();
            foreach (var (k, v) in rows) Next[k] = v;
            (Sent, Arrived, Sacked, Left, Freed) = (c[0], c[1], c[2], c[3], c[4]);
        };
    }

    public void Tick(World w, float dt, IRelations rel)
    {
        foreach (var b in w.Bands)
            if (b.Alive && Mine(b) && w.Now - b.Born > Cfg.MaxAgeHours) { w.Disband(b); Strays++; }

        foreach (var rule in Cfg.Rules)
        {
            int f = w.FindFaction(rule.Faction);
            if (f < 0 || !w.Factions[f].Enabled || w.Factions[f].Fauna) continue;
            float every = Math.Max(1, rule.EveryHours);
            if (!Next.TryGetValue(rule.Faction, out double next)) Next[rule.Faction] = next = w.Now + every * w.Rng.Range(0.25f, 1.0f);
            if (w.Now < next) continue;
            Next[rule.Faction] = w.Now + every * w.Rng.Range(0.75f, 1.25f);
            if (w.Bands.Any(b => b.Alive && Mine(b) && b.Faction == f)) { StillOut++; continue; }
            if (Pick(w, rule, f, rel) is not var (from, target)) { NoTarget++; continue; }
            Launch(w, rule, f, from, target);
        }
    }

    internal static bool Named(List<string> list, Place place) => list.Contains(place.Name) || (place.Key.Length > 0 && list.Contains(place.Key));

    /// <summary>
    /// The raid's target and where it starts: among the enemy places in reach, the one that is weakly held and near (its defenders' power
    /// plus a little for distance, with some chance), from the raiders' own place nearest to it.
    /// </summary>
    internal (Place From, Place Target)? Pick(World w, RaidRule rule, int f, IRelations rel)
    {
        var own = w.Places.Where(p => p.Owner == f && p.Active && !p.Locked && p.Kind != PlaceKind.Lair).ToList();
        if (own.Count == 0) return null;
        Place? best = null, bestFrom = null;
        float bestScore = float.MaxValue;
        foreach (var o in w.Places)
        {
            if (o.Owner < 0 || o.Owner == f || o.PlayerOwned || !o.Active || o.Locked || o.Kind == PlaceKind.Lair || o.Ruin) continue;
            if (!rule.Enemies.Contains(w.Factions[o.Owner].Key) || !w.Hostile(f, o.Owner, rel)) continue;
            if (Named(rule.Never, o) || (rule.NoBases && o.Kind == PlaceKind.Base) || w.Besieged(o.Id)) continue;
            var from = own.MinBy(p => Vector2.DistanceSquared(p.Pos, o.Pos))!;
            float d = Vector2.Distance(from.Pos, o.Pos);
            if (d > rule.Range) continue;
            float score = (1 + w.SettledPower(o.Id, o.Owner)) * (1 + d / Math.Max(1, rule.Range)) * w.Rng.Range(0.7f, 1.3f)
                * (Named(rule.Prefer, o) ? 0.35f : 1);
            if (score < bestScore) (bestScore, best, bestFrom) = (score, o, from);
        }

        return best == null ? null : (bestFrom!, best);
    }

    /// <summary>Sends the rule's party from <paramref name="from"/> at <paramref name="target"/>. False: no band could be raised.</summary>
    public bool Launch(World w, RaidRule rule, int f, Place from, Place target, float startWithin = 0)
    {
        // never raised in front of the player (a test's raid starts where the test says)
        if (startWithin <= 0 && w.NearestPlayerDist(from.Pos) < w.Cfg.NoSpawnRadius) { NearPlayer++; return false; }
        var party = new List<Band>();
        for (int k = 0; k < Math.Clamp(rule.PartySize, 1, 3); k++)
        {
            if (w.FindBand(w.SpawnBand(f, from.Id, BandRole.Invader, from.Pos, Cfg.Name)) is not { } b) break;
            float d = Vector2.Distance(b.Pos, target.Pos);
            if (startWithin > 0 && d > startWithin) b.Pos = target.Pos + (b.Pos - target.Pos) / d * startWithin;
            w.Send(b, target.Id, BandRole.Invader);
            party.Add(b);
        }

        if (party.Count == 0) { NoRoom++; return false; }
        Sent++;
        w.Emit(EventType.Invasion, f, target.Owner, target.Id, from.Pos, 2, "raid", w.Factions[f].Name, target.Name, from.Name,
            World.Num(party.Count), w.FullName(party[0].Leader));
        return true;
    }

    /// <summary>
    /// A test's raid at once, from at most <paramref name="startWithin"/> away: the first rule whose faction is an enemy of the place's
    /// holder in the rule and in the game's relations.
    /// </summary>
    public string? Force(World w, Place target, IRelations rel, float startWithin)
    {
        if (target.Ruin) return null;
        foreach (var rule in Cfg.Rules)
        {
            int f = w.FindFaction(rule.Faction);
            if (f < 0 || target.Owner < 0 || !rule.Enemies.Contains(w.Factions[target.Owner].Key) || !w.Hostile(f, target.Owner, rel)) continue;
            var own = w.Places.Where(p => p.Owner == f && p.Active && !p.Locked).ToList();
            if (own.Count == 0) continue;
            var from = own.MinBy(p => Vector2.DistanceSquared(p.Pos, target.Pos))!;
            if (!Launch(w, rule, f, from, target, startWithin)) continue;
            var b = w.Bands.Last(x => x.Alive && Mine(x) && x.Faction == f);
            return FormattableString.Invariant($"{w.Factions[f].Name} raid {target.Name} from {from.Name}: band {b.Id} ({b.Size}) at ({b.Pos.X:0}, {b.Pos.Y:0}), {Vector2.Distance(b.Pos, target.Pos):0} away");
        }

        return null;
    }

    /// <summary>Counts a raid band's fights: most raids are met on the way in, before they "arrive".</summary>
    public void OnFightEnd(World w, Band? winner, Band? loser, IRelations rel)
    {
        if ((winner != null && Mine(winner)) || (loser != null && Mine(loser))) Fights++;
    }

    public bool OnArrive(World w, Band b, IRelations rel)
    {
        if (!Mine(b)) return false;
        b.State = BandState.Settled;
        if (w.PlaceById(b.Target) is not { } t || t.Owner == b.Faction) { w.Disband(b); return true; }      // home: the raid is over
        b.StayUntil = w.Now + Math.Max(0.5f, RuleOf(w, b)?.StayHours ?? 3);
        Arrived++;
        return true;
    }

    public bool Think(World w, Band b, IRelations rel)
    {
        if (!Mine(b)) return false;
        if (b.State != BandState.Settled) { b.State = BandState.Settled; return true; }
        if (w.PlaceById(b.Home) is { } home && home.Owner == b.Faction && w.Settled(b, home.Id)) { w.Disband(b); return true; }   // beaten back home
        if (w.Now < b.StayUntil) return true;

        if (w.PlaceById(b.Target) is { Owner: >= 0 } t && t.Owner != b.Faction && w.Settled(b, t.Id) && Tell(w, b.Faction, t.Id))
        {
            string who = w.Factions[b.Faction].Name;
            if (w.CountSettled(t.Id, t.Owner) == 0)
            {
                Sacked++;
                t.LastFight = w.Now;
                w.Emit(EventType.Info, b.Faction, t.Owner, t.Id, t.Pos, 2, "raid_sacked", who, t.Name);
                if (RuleOf(w, b) is { } rule && Named(rule.FreesAt, t))
                {
                    // the place's own prisoners (Rebirth's are the game's, not the war's): a few get away; the holder's war slaves too, if it has any
                    int free = w.Rng.Int(2, 6);
                    if (w.Modules.OfType<Slavery>().FirstOrDefault() is { } sl && t.Owner < sl.Slaves.Count && sl.Slaves[t.Owner] > 0)
                        sl.Slaves[t.Owner] -= Math.Min(sl.Slaves[t.Owner], free);
                    Freed += free;
                    w.Emit(EventType.Info, b.Faction, t.Owner, t.Id, t.Pos, 2, "raid_freed", who, World.Num(free), t.Name);
                }
            }
            else
            {
                Left++;
                w.Emit(EventType.Info, b.Faction, t.Owner, t.Id, t.Pos, 1, "raid_left", who, t.Name);
            }
        }

        int dest = w.PlaceById(b.Home) is { } h && h.Owner == b.Faction ? h.Id : w.NearestOwnedPlace(b.Pos, b.Faction);
        if (dest < 0) { w.Disband(b); return true; }
        b.Home = dest;
        w.Send(b, dest, BandRole.Invader);
        return true;
    }

    /// <summary>True once per raid on a place: the first band to leave tells its end.</summary>
    bool Tell(World w, int faction, int place)
    {
        long key = ((long)faction << 32) | (uint)place;
        if (_told.TryGetValue(key, out double at) && w.Now - at < 12) return false;
        _told[key] = w.Now;
        return true;
    }

    RaidRule? RuleOf(World w, Band b) =>
        b.Faction >= 0 && b.Faction < w.Factions.Count ? Cfg.Rules.Find(r => r.Faction == w.Factions[b.Faction].Key) : null;
}
