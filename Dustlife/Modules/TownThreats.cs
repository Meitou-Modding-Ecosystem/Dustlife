// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;

namespace Dustlife.Modules;

public sealed class TownThreatsConfig
{
    public string Name = "townthreat";
    /// <summary>A place marked with this key prefix and <see cref="Place.PlayerOwned"/> is a player's town in the war.</summary>
    public string KeyPrefix = "fiefdom:";
    /// <summary>Game hours: a new town's peace, the warning before a march, the besiegers' wait for an absent player, the peace after an attack,
    /// how long a fight in the game may stay undecided, and how long the winners stay in a sacked town.</summary>
    public double GraceHours = 240, WarnHoursMin = 48, WarnHoursMax = 72, WaitHours = 120, BetweenHours = 168, LiveHours = 12, SackHours = 6;
    /// <summary>The player's people this near the town: the fight is theirs to see, and nothing is decided without it.</summary>
    public float NearRadius = 7000;
    /// <summary>How far out the besiegers sit: far enough that their real camp can appear while the player's people stand in the town.</summary>
    public float SiegeOffset = 3600;
    /// <summary>
    /// Who can attack, by faction key: the people in one of its squads, and how far it marches. A faction that is not here has no real
    /// squad to send, and an army nobody can see never comes (0.17.1 announced such sieges). Filled by the game's side; empty: no attacks.
    /// </summary>
    public Dictionary<string, (int People, float Reach)> Attackers = new(StringComparer.Ordinal);
    /// <summary>The attack's size: this many people, and so many more for each of the town's guards, in whole bands.</summary>
    public float BasePeople = 8, PeoplePerGuard = 1.5f;
    public int MaxParty = 3;
    /// <summary>The share of the town's stores carried off when nobody came, and when the town was beaten in a fight.</summary>
    public float AwayShare = 0.10f, SackShare = 0.20f;
}

public enum ThreatNote { Warned, Marching, Arrived, Waiting, CalledOff, DrivenOff, GaveUp, CouldNotBreakIn, Sacked, Left }

/// <summary>What the game's side tells the player and does: <see cref="Share"/> of the town's stores go with the attackers when above 0.</summary>
public readonly record struct ThreatNotice(ThreatNote Kind, int Place, int Faction, int From, double Hours, float Share, string Motive);

/// <summary>
/// The war reaches a player's town (user, 2026-12-29: "The war should not pass fiefdom"). A town of the player's (a place the game's side
/// adds, <see cref="Place.PlayerOwned"/>) is left alone for its first days. Then a faction that is the player's enemy in the game's own
/// relations, has a base in reach, real squads to send and a reason (slavers come for people, the others for the town's stores) plans an attack and says so at
/// least two days ahead. Its bands march, camp outside the town and besiege it. The rule that makes it fair: nothing is decided where
/// the player's people are not. Away, the besiegers wait up to five days, then go home with a small share of the stores. With the player's
/// people there, the fight in the game decides (<see cref="ReportLive"/>): beaten attackers are gone, a beaten town is sacked for a few
/// hours. The town is never taken. One attack at a time per town, a week apart.
/// </summary>
public sealed class TownThreats(TownThreatsConfig cfg) : IModule, ISavedModule
{
    public TownThreatsConfig Cfg { get; } = cfg;

    sealed class Town
    {
        public double FirstSeen = -1, NextAfter, MarchAt = -1, ArrivedAt = -1, NearSince = -1, SackedAt = -1, LastDaily = -1;
        public int Faction = -1, From = -1, Wins;
        public bool Marched, LiveWon;
        public string Motive = "";
    }

    readonly Dictionary<string, Town> _towns = new(StringComparer.Ordinal);

    readonly List<ThreatNotice> _outbox = [];

    /// <summary>What happened since the last call, for the game's side to tell and to act on (a step of the war is several ticks).</summary>
    public List<ThreatNotice> Drain()
    {
        var all = _outbox.ToList();
        _outbox.Clear();
        return all;
    }

    /// <summary>The town's guards and the units in its stores, read from the game (null, or a town it does not know: none).</summary>
    public Func<int, (int Guards, int Stock)>? Read;

    public long Warned, Marched, Arrived, CalledOff, DrivenOff, GaveUp, Stalled, Sacked, NoEnemy, NoRoom, Strays;

    public string Name => Cfg.Name;

    public static TownThreats? Of(World w) => w.Modules.OfType<TownThreats>().FirstOrDefault();

    bool Mine(Band b) => b.Owner == Cfg.Name;

    bool IsTown(Place p) => p.PlayerOwned && p.Active && p.Key.StartsWith(Cfg.KeyPrefix, StringComparison.Ordinal);

    /// <summary>The attack on this town now: its faction, and whether it has marched (-1: none).</summary>
    public (int Faction, bool Marched, double MarchAt) AttackOn(Place p) =>
        _towns.TryGetValue(p.Key, out var t) ? (t.Faction, t.Marched, t.MarchAt) : (-1, false, -1);

    public void Save(BinaryWriter w)
    {
        w.Write(_towns.Count);
        foreach (var (k, t) in _towns.OrderBy(x => x.Key, StringComparer.Ordinal)) { w.Write(k); w.Write(t.FirstSeen); w.Write(t.NextAfter); }
    }

    /// <summary>Only a town's age and its peace are kept: an attack under way at a save is called off at the load (its bands go home).</summary>
    public Action Load(BinaryReader r, SaveMap map)
    {
        int n = WorldSave.Count(r);
        var rows = new List<(string, double, double)>();
        for (int i = 0; i < n; i++) rows.Add((r.ReadString(), WorldSave.FinD(r), WorldSave.FinD(r)));
        return () =>
        {
            _towns.Clear();
            foreach (var (k, first, next) in rows) _towns[k] = new Town { FirstSeen = first, NextAfter = next };
        };
    }

    /// <summary>
    /// The fight in the game at a besieged town, as counted there: the attackers on their feet in the town and the player's people on theirs.
    /// The attackers have won it when they outnumber the defenders two to one, twice running.
    /// </summary>
    public void ReportLive(Place p, int attackers, int defenders)
    {
        if (!_towns.TryGetValue(p.Key, out var t) || !t.Marched || t.ArrivedAt < 0 || t.SackedAt >= 0) return;
        t.Wins = attackers >= 3 && defenders * 2 < attackers ? t.Wins + 1 : 0;
        if (t.Wins >= 2) t.LiveWon = true;
    }

    public void Tick(World w, float dt, IRelations rel)
    {
        if (_outbox.Count > 256) _outbox.RemoveRange(0, _outbox.Count - 256);       // nobody reads them: keep the newest
        var towns = w.Places.Where(IsTown).ToList();
        var targeted = new HashSet<int>(towns.Where(p => _towns.TryGetValue(p.Key, out var t) && t.Marched).Select(p => p.Id));
        foreach (var b in w.Bands)
        {
            // a band of an attack that is no more (a load, a town that is gone): home
            if (!b.Alive || !Mine(b) || targeted.Contains(b.Target) || w.PlaceById(b.Target) is { Owner: var o } && o == b.Faction) continue;
            Strays++;
            GoHome(w, b);
        }

        foreach (var p in towns)
        {
            if (!_towns.TryGetValue(p.Key, out var t)) _towns[p.Key] = t = new Town();
            if (t.FirstSeen < 0) (t.FirstSeen, t.NextAfter) = (w.Now, w.Now + Cfg.GraceHours);
            if (t.Faction < 0) Plan(w, p, t, rel);
            else if (!t.Marched) March(w, p, t, rel);
            else Besiege(w, p, t);
        }
    }

    void Plan(World w, Place p, Town t, IRelations rel)
    {
        if (w.Now < t.NextAfter) return;
        var (guards, stock) = Read?.Invoke(p.Id) ?? (0, 0);
        int best = -1, from = -1;
        float bestD = float.MaxValue;
        string motive = "";
        for (int f = 0; f < w.Factions.Count; f++)
        {
            var fac = w.Factions[f];
            if (fac.Fauna || !fac.Enabled || !rel.HostileToPlayer(f) || !Cfg.Attackers.TryGetValue(fac.Key, out var force)) continue;
            string why = fac.Slaver ? "slaves" : stock > 0 ? "plunder" : "";
            if (why.Length == 0) continue;                                   // an enemy with nothing to gain stays home
            foreach (var o in w.Places)
            {
                // slavers hold camps and farms, no city: they come from those
                if (o.Owner != f || !(o.Kind == PlaceKind.Base || (fac.Slaver && o.Kind == PlaceKind.Resource)) || !o.Active || o.Locked) continue;
                float d = Vector2.Distance(o.Pos, p.Pos);
                if (d > force.Reach || d >= bestD) continue;
                (best, from, bestD, motive) = (f, o.Id, d, why);
            }
        }

        if (best < 0)
        {
            NoEnemy++;
            t.NextAfter = w.Now + 24;
            return;
        }

        (t.Faction, t.From, t.Motive, t.Marched) = (best, from, motive, false);
        t.MarchAt = w.Now + w.Rng.Range((float)Cfg.WarnHoursMin, (float)Cfg.WarnHoursMax);
        Warned++;
        _outbox.Add(new ThreatNotice(ThreatNote.Warned, p.Id, best, from, t.MarchAt - w.Now, 0, motive));
    }

    /// <summary>The bands an attack brings: sized in people to the town's guards, so a horde and a handful both come in fitting numbers.</summary>
    public int PartySize(string faction, int guards) =>
        Cfg.Attackers.TryGetValue(faction, out var force) && force.People > 0
            ? Math.Clamp((int)MathF.Round((Cfg.BasePeople + guards * Cfg.PeoplePerGuard) / force.People), 1, Cfg.MaxParty)
            : 1;

    void March(World w, Place p, Town t, IRelations rel)
    {
        if (w.PlaceById(t.From) is not { } from || from.Owner != t.Faction || !rel.HostileToPlayer(t.Faction))
        {
            CalledOff++;                                                     // peace was made, or their base is lost
            _outbox.Add(new ThreatNotice(ThreatNote.CalledOff, p.Id, t.Faction, t.From, 0, 0, t.Motive));
            End(w, t, Cfg.BetweenHours / 2);
            return;
        }

        if (w.Now < t.MarchAt) return;
        if (w.NearestPlayerDist(from.Pos) < w.Cfg.NoSpawnRadius) { t.MarchAt = w.Now + 6; return; }   // never raised in front of the player
        int guards = Read?.Invoke(p.Id).Guards ?? 0;
        int party = PartySize(w.Factions[t.Faction].Key, guards), sent = 0;
        for (int k = 0; k < party; k++)
        {
            if (w.FindBand(w.SpawnBand(t.Faction, from.Id, BandRole.Invader, from.Pos, Cfg.Name)) is not { } b) break;
            w.Send(b, p.Id, BandRole.Invader);
            sent++;
        }

        if (sent == 0) { NoRoom++; t.MarchAt = w.Now + 12; return; }
        t.Marched = true;
        Marched++;
        _outbox.Add(new ThreatNotice(ThreatNote.Marching, p.Id, t.Faction, t.From, 0, 0, t.Motive));
    }

    void Besiege(World w, Place p, Town t)
    {
        var mine = w.Bands.Where(b => b.Alive && Mine(b) && b.Target == p.Id).ToList();
        if (mine.Count == 0)
        {
            if (t.SackedAt < 0)
            {
                DrivenOff++;                                                 // met on the road, or beaten at the town
                _outbox.Add(new ThreatNotice(ThreatNote.DrivenOff, p.Id, t.Faction, t.From, 0, 0, t.Motive));
            }

            End(w, t, Cfg.BetweenHours);
            return;
        }

        if (!mine.Any(b => b.State == BandState.Siege)) return;              // still on the road
        if (t.ArrivedAt < 0)
        {
            t.ArrivedAt = t.LastDaily = w.Now;
            Arrived++;
            _outbox.Add(new ThreatNotice(ThreatNote.Arrived, p.Id, t.Faction, t.From, Cfg.WaitHours, 0, t.Motive));
        }

        if (t.SackedAt >= 0)
        {
            if (w.Now - t.SackedAt < Cfg.SackHours) return;
            Leave(w, p, t, mine, ThreatNote.Left, 0);
            return;
        }

        if (w.NearestPlayerDist(p.Pos) <= Cfg.NearRadius)
        {
            if (t.NearSince < 0) t.NearSince = w.Now;
            if (t.LiveWon)
            {
                t.SackedAt = w.Now;
                Sacked++;
                _outbox.Add(new ThreatNotice(ThreatNote.Sacked, p.Id, t.Faction, t.From, Cfg.SackHours, Cfg.SackShare, t.Motive));
            }
            else if (w.Now - t.NearSince > Cfg.LiveHours)
            {
                Stalled++;
                Leave(w, p, t, mine, ThreatNote.CouldNotBreakIn, 0);
            }

            return;
        }

        t.NearSince = -1;
        t.Wins = 0;
        double left = Cfg.WaitHours - (w.Now - t.ArrivedAt);
        if (left <= 0)
        {
            GaveUp++;
            Leave(w, p, t, mine, ThreatNote.GaveUp, Cfg.AwayShare);
        }
        else if (w.Now - t.LastDaily >= 24)
        {
            t.LastDaily = w.Now;
            _outbox.Add(new ThreatNotice(ThreatNote.Waiting, p.Id, t.Faction, t.From, left, 0, t.Motive));
        }
    }

    void Leave(World w, Place p, Town t, List<Band> mine, ThreatNote note, float share)
    {
        _outbox.Add(new ThreatNotice(note, p.Id, t.Faction, t.From, 0, share, t.Motive));
        foreach (var b in mine) GoHome(w, b);
        End(w, t, Cfg.BetweenHours);
    }

    void End(World w, Town t, double peace)
    {
        (t.Faction, t.From, t.Marched, t.LiveWon, t.Wins, t.Motive) = (-1, -1, false, false, 0, "");
        (t.MarchAt, t.ArrivedAt, t.NearSince, t.SackedAt, t.LastDaily) = (-1, -1, -1, -1, -1);
        t.NextAfter = w.Now + peace;
    }

    void GoHome(World w, Band b)
    {
        int dest = w.PlaceById(b.Home) is { } h && h.Owner == b.Faction ? h.Id : w.NearestOwnedPlace(b.Pos, b.Faction);
        if (dest < 0) { w.Disband(b); return; }
        b.Home = dest;
        w.Send(b, dest, BandRole.Invader);
    }

    public bool OnArrive(World w, Band b, IRelations rel)
    {
        if (!Mine(b)) return false;
        if (w.PlaceById(b.Target) is not { } t || !IsTown(t)) { w.Disband(b); return true; }      // home again: the attack is over
        b.State = BandState.Siege;
        b.StayUntil = double.MaxValue;
        var from = w.PlaceById(b.Home)?.Pos ?? b.Pos;
        float d = Vector2.Distance(from, t.Pos);
        b.Pos = d > 1 ? t.Pos + (from - t.Pos) / d * Cfg.SiegeOffset : t.Pos + new Vector2(Cfg.SiegeOffset, 0);   // outside, on their own side
        return true;
    }

    public bool Think(World w, Band b, IRelations rel) => Mine(b);                               // this module's Tick moves them

    public string Report() => FormattableString.Invariant(
        $"your towns in the war: {_towns.Count} known, {_towns.Count(x => x.Value.Faction >= 0)} threatened now; {Warned} attacks warned of, {Marched} marched, {Arrived} reached a town, {DrivenOff} driven off, {Sacked} towns sacked in a fight, {GaveUp} sieges given up with nobody there, {Stalled} that could not break in, {CalledOff} called off, {NoEnemy} checks with no enemy in reach, {Strays} bands sent home");
}
