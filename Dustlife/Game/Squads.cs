// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Globalization;
using System.Numerics;
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>What the game can do with squads for Dustlife (the engine's world hooks; a fake in the tests).</summary>
public interface ISquadHost
{
    /// <summary>
    /// Spawns a real squad of <paramref name="template"/> for Dustlife's faction <paramref name="faction"/>, homed at Dustlife's place
    /// <paramref name="home"/>, near <paramref name="at"/>, tagged, held and sent toward <paramref name="goal"/>. The squad's id, or -1.
    /// </summary>
    int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag);

    /// <summary>Sends a held squad toward a point.</summary>
    void Send(int squad, Vector2 goal);

    /// <summary>The squad's state, or null when the game has no such squad (beaten and removed, or never saved).</summary>
    (bool Dead, int Size, Vector2 Pos)? Look(int squad);

    /// <summary>Every squad with a Dustlife tag (after a load: squad ids are new, the tags are kept).</summary>
    IEnumerable<(int Squad, string Tag)> Tagged();

    /// <summary>Whether this game can take a squad back (Meitou's <c>PopulationSystem.DespawnPlatoon</c>); false: squads stay the game's for good.</summary>
    bool CanGiveBack => false;

    /// <summary>Removes the squad from the game so its band goes back to Dustlife; false when the game refused (or can't).</summary>
    bool GiveBack(int squad) => false;

    /// <summary>Whether the squad's characters exist in the world now (someone may be watching), as opposed to a stand-in.</summary>
    bool Loaded(int squad) => true;

    /// <summary>
    /// Whether a hold also stops a loaded squad's members (code-mod API 1 and 2, Meitou 0.22.1 and older: the mod must then walk them). Since
    /// API 3 a hold is off screen only and loaded members run their own package.
    /// </summary>
    bool HoldStopsLoaded => false;

    /// <summary>
    /// Orders a loaded squad's members a short leg toward the goal; false when it is fighting or nobody can walk. A hold and its goal move a
    /// squad only off screen: once loaded, its members follow their own patrol routine and never get where the band is going (seen in the
    /// 2026-12-23 run: a supply column hung about 17 hours short of its siege).
    /// </summary>
    bool March(int squad, Vector2 goal) => false;

    /// <summary>Whether anyone of a loaded squad who can stand is in combat.</summary>
    bool Fighting(int squad) => false;

    /// <summary>
    /// Someone of a loaded squad is attacked: takes the walking orders off, and those not in the fight protect the one attacked.
    /// </summary>
    void Defend(int squad) { }

    /// <summary>Takes Dustlife's orders off a loaded squad, so its members' own minds decide; it stays held.</summary>
    void StandDown(int squad) { }

    /// <summary>
    /// Orders the members of a loaded squad who stand farther than <paramref name="loose"/> from a point a leg toward it; false when it is
    /// fighting or nobody had to walk. For a siege camp: in view its members follow their own patrol routine and leave the camp otherwise
    /// (run of 2026-12-26: three camps 3,355 to 12,421 units from their town within minutes).
    /// </summary>
    bool Gather(int squad, Vector2 at, float loose) => false;

    /// <summary>Holds or releases the squad (a release lets its members' own minds run while loaded).</summary>
    void SetHeld(int squad, bool held) { }
}

/// <summary>The hand-over's numbers.</summary>
public sealed class SquadConfig
{
    /// <summary>A marching band this close to one of the player's people is handed to the game; never closer than the minimum (not in view).</summary>
    public float HandOverRadius = 7000, MinRadius = 2500;
    /// <summary>At most this many bands are the game's squads at once, and one more per sync.</summary>
    public int MaxSquads = 4;
    /// <summary>
    /// With a game that can take squads back: a squad farther than this from all of the player's people for <see cref="FarSyncs"/> syncs in a
    /// row goes back to Dustlife (beyond the hand-over radius, so a band at the edge doesn't flip back and forth).
    /// </summary>
    public float GiveBackRadius = 9000;
    public int FarSyncs = 4;
    /// <summary>A squad within this of its band's goal while nobody can see it (a stand-in) goes back to Dustlife, which settles the arrival.</summary>
    public float GoalRadius = 500;
    /// <summary>A band given back isn't handed over again for this many syncs (about a game day).</summary>
    public int CooldownSyncs = 96;
    /// <summary>
    /// A band besieging a place near the player's people becomes a real camp outside it, on its own allowance: camps don't count toward
    /// <see cref="MaxSquads"/>, the squads all mods share, or the gate (they sit at a siege; they are not on the roads and not sent at the player).
    /// </summary>
    public bool SiegeCamps = true;
    public int MaxSiegeCamps = 6;
    /// <summary>How far from the besieged place a camp stands (world units, about 10 a metre): in sight of the town, out of its guards' reach.</summary>
    public float CampDistance = 2600;
    /// <summary>A camp's people may stand this far from its point before they are walked back.</summary>
    public float CampLoose = 500;
    /// <summary>Once the place is ready to fall, the camps in view walk in and fight its defenders for real.</summary>
    public bool CampAssault = true;
    /// <summary>
    /// A minor war has no siege clock, so its camp goes in by time: it stands at its camp point this many game hours (the player sees it
    /// gather), then walks in. It goes in at once when the place has no defender left in the war (a walk-over).
    /// </summary>
    public float MinorCampHours = 2;
    /// <summary>
    /// The wars whose marching bands may become real squads, by their module name: the main war, and the minor wars when they are on.
    /// A minor war's siege is a camp too; it walks in after <see cref="MinorCampHours"/>.
    /// </summary>
    public HashSet<string> Wars = ["warfare"];
    /// <summary>
    /// The raid modules (also in <see cref="Wars"/>): a raid party settled at the enemy place it hit is kept in the place, its squad's own
    /// patrol aside, until the band leaves.
    /// </summary>
    public HashSet<string> Raids = [];
    /// <summary>Squad templates by faction key: an invader's and a patrol's.</summary>
    public Dictionary<string, (string Invader, string Patrol)> Templates = [];
    /// <summary>A module's own squads by faction key, used for its bands in place of <see cref="Templates"/> (by the band's owner).</summary>
    public Dictionary<string, Dictionary<string, string>> OwnTemplates = [];
    /// <summary>A module's own camp distance, in place of <see cref="CampDistance"/> (by the band's owner).</summary>
    public Dictionary<string, float> OwnCampDistance = [];

    /// <summary>The squad that stands in for this band, or null when its faction has none.</summary>
    public string? TemplateFor(string owner, string faction, bool invader) =>
        OwnTemplates.TryGetValue(owner, out var own) ? own.GetValueOrDefault(faction)
        : Templates.TryGetValue(faction, out var t) ? (invader ? t.Invader : t.Patrol) : null;

    public float CampDistanceFor(string owner) => OwnCampDistance.TryGetValue(owner, out float d) ? d : CampDistance;
}

/// <summary>
/// Hands Dustlife's bands to the game as real squads near the player (port step 5c), the KVS fidelity step: a marching invader or patrol
/// within <see cref="SquadConfig.HandOverRadius"/> becomes the game's squad of its faction's war template, tagged <c>dustlife:&lt;band&gt;</c>,
/// walking to the band's goal. The band is then external: its position and losses come from the squad, and if the squad is gone the band
/// is gone. Only marching bands near the player are handed over, and never more than a few. Where the game can take a squad back
/// (<see cref="ISquadHost.CanGiveBack"/>, Meitou's <c>DespawnPlatoon</c>), a squad that has walked far from the player's people, or reached
/// its goal unseen, goes back to Dustlife and its band runs on in the simulation; without it a squad stays the game's for good.
/// </summary>
public sealed class Squads(SquadConfig cfg)
{
    public const string TagPrefix = "dustlife:";
    readonly Dictionary<int, int> _squadOf = [];
    /// <summary>The handed-over bands themselves: one that finishes its job is gone from the world before the gate hears of it.</summary>
    readonly Dictionary<int, Band> _bands = [];
    readonly Dictionary<int, Vector2> _goalOf = [];
    readonly Dictionary<int, int> _farFor = [];
    readonly Dictionary<int, long> _cooldownUntil = [];
    bool _relinked;
    /// <summary>The bands in the game as siege camps (a subset of the handed-over ones).</summary>
    readonly HashSet<int> _camps = [];
    public IReadOnlyCollection<int> Camps => _camps;
    /// <summary>Besieging bands handed over as camps, marching squads that became camps on reaching their siege, and syncs with no camp left to give.</summary>
    public long CampsHandedOver, CampsFromMarch, AtCampCap;
    /// <summary>Where each camp stands; and the legs its people were walked back there, the camps sent in at a place ready to fall.</summary>
    readonly Dictionary<int, Vector2> _campAt = [];
    /// <summary>Where a camp band's camp is, once it has one (the camp's furniture stands there: <see cref="CampSites"/>).</summary>
    public Vector2? CampAt(int band) => _campAt.TryGetValue(band, out var at) ? at : null;
    readonly HashSet<int> _assaulting = [];
    /// <summary>When each minor-war camp began to stand at its point (game hours; not saved: a loaded camp waits again).</summary>
    readonly Dictionary<int, double> _campSince = [];
    public long MinorCampAssaults;
    public long CampGathered, CampAssaults;
    /// <summary>Legs that walked a raid party's people into the place they raid.</summary>
    public long RaidGathered;

    /// <summary>Where a camp belongs now: its camp point, or the place itself once that is ready to fall (the assault).</summary>
    Vector2? CampGoal(World w, Band b)
    {
        if (!_camps.Contains(b.Id) || b.State != BandState.Siege || w.PlaceById(b.Target) is not { } place) return null;
        if (!_campAt.TryGetValue(b.Id, out var at)) at = _campAt[b.Id] = CampPoint(place.Pos, b.Pos, Cfg.CampDistanceFor(b.Owner));
        bool minor = b.Owner != "warfare" && Cfg.Wars.Contains(b.Owner);
        bool goIn;
        if (minor)
        {
            if (!_campSince.TryGetValue(b.Id, out double since)) since = _campSince[b.Id] = w.Now;
            goIn = w.Now - since >= Cfg.MinorCampHours
                || (w.GetModule(b.Owner) is Modules.Warfare mw && place.Id < mw.Ps.Count && mw.Ps[place.Id].SiegeSince >= 0);
        }
        else goIn = w.GetModule("warfare") is Modules.Warfare wf && place.Id < wf.Ps.Count && wf.Ps[place.Id].Phase >= 3;

        if (Cfg.CampAssault && goIn)
        {
            if (_assaulting.Add(b.Id))
            {
                CampAssaults++;
                if (minor) MinorCampAssaults++;
            }

            return place.Pos;
        }

        _assaulting.Remove(b.Id);
        return at;
    }

    /// <summary>Keeps a camp at its point (or walks it in): a leg for its people in view, the goal again for a stand-in that drifted.</summary>
    void KeepCamp(World w, ISquadHost host, Band b, int squad)
    {
        if (host.HoldStopsLoaded || CampGoal(w, b) is not { } at) return;
        if (host.Loaded(squad))
        {
            if (!_calm.ContainsKey(b.Id) && host.Gather(squad, at, Cfg.CampLoose)) CampGathered++;
        }
        else if (_goalOf.GetValueOrDefault(b.Id) != at)
        {
            host.Send(squad, at);
            _goalOf[b.Id] = at;
        }
    }

    public SquadConfig Cfg { get; } = cfg;

    /// <summary>The shared limits a hand-over asks first (Rivalry Core's, <see cref="RivalryLink"/>); null: Dustlife's own cap only.</summary>
    public IHandOverGate? Gate { get; set; }

    /// <summary>
    /// The real squads all mods share near the player (War Orchestration's, <see cref="WarOrchestrationLink"/>), on top of
    /// <see cref="SquadConfig.MaxSquads"/>; null: Dustlife's own cap only. A band holds one from its hand-over until its squad leaves the world.
    /// </summary>
    public ISharedSquads? Shared { get; set; }

    /// <summary>Hand-overs that waited for one of the shared squads, and squads found after a load that none was free for (they stay).</summary>
    public long HeldByShared, OverShared;

    /// <summary>Squads let go in view (<see cref="Dismiss"/>) that still hold a shared one: until they are gone or out of sight.</summary>
    readonly Dictionary<int, int> _leaving = [];

    /// <summary>
    /// The world's squads from before this start or load take their shared ones first, before any mod fields a new squad. One that finds none
    /// free stays in the world all the same (it may be in front of the player); it asks again at each sync, and until every one of them holds
    /// one, no new band is handed over: the claim of a new band is refused for the same reason.
    /// </summary>
    public void ClaimFound(World w, ISquadHost host)
    {
        if (Shared is not { } shared) return;

        foreach (var (_, tag) in host.Tagged())
            if (w.FindBand(BandOf(tag)) is { Alive: true, External: true } b && !IsCampNow(b) && !shared.Claim(b.Id)) OverShared++;
    }

    /// <summary>Squads in the game that hold none of the shared ones (more were in the save than are free).</summary>
    public int WithoutShared => Shared is { } shared ? _squadOf.Keys.Count(b => !_camps.Contains(b) && !shared.Holds(b)) : 0;

    /// <summary>A band at its siege is a camp when camps are on (also straight after a load, before the list is rebuilt).</summary>
    bool IsCampNow(Band b) => Cfg.SiegeCamps && b.State == BandState.Siege;

    void KeepShared(ISquadHost host)
    {
        if (Shared is not { } shared) return;

        ReleaseLeft(host);
        foreach (int band in _squadOf.Keys.Where(b => !_camps.Contains(b)).Order().ToList())
            if (!shared.Claim(band)) return;
    }

    readonly List<(int Band, int Squad)> _leavingDone = [];

    /// <summary>Gives back the shared squads of squads let go that are gone or out of sight.</summary>
    void ReleaseLeft(ISquadHost host)
    {
        if (_leaving.Count == 0) return;
        _leavingDone.Clear();
        foreach (var (band, squad) in _leaving)
        {
            if (host.Look(squad) is { Dead: false } && host.Loaded(squad)) continue;
            _leavingDone.Add((band, squad));
        }
        for (int i = 0; i < _leavingDone.Count; i++)
        {
            var (band, _) = _leavingDone[i];
            _leaving.Remove(band);
            Shared?.Release(band);
        }
    }

    /// <summary>
    /// With the war switched off no sync runs and nobody follows the squads: each holds its shared one only while it is in sight. Switched on
    /// again, the next sync claims for those still there.
    /// </summary>
    public void Idle(ISquadHost host)
    {
        if (Shared is not { } shared) return;

        ReleaseLeft(host);
        foreach (var (band, squad) in _squadOf)
            if (!_camps.Contains(band) && (host.Look(squad) is not { Dead: false } || !host.Loaded(squad))) shared.Release(band);
    }

    /// <summary>Bands in the ring the gate held back (each waits its turn while a farther one may go).</summary>
    public long HeldByGate;

    /// <summary>Bands handed over, bands lost with their squad, squads found again after a load (a rule that never fires is a failed test).</summary>
    public long HandedOver, LostWithSquad, Relinked;

    /// <summary>Squads whose band finished its job (a supply column that delivered).</summary>
    public long Dismissed;

    /// <summary>Squads given back to Dustlife: far from the player, or at their goal unseen; and the game refusing one.</summary>
    public long GivenBackFar, GivenBackAtGoal, GiveBackRefused;

    /// <summary>Platoon lifecycle notices received through <c>IPlatoonObserver</c>.</summary>
    public long ArrivedNotices, RemovedNotices;

    /// <summary>Loaded squads released so their own minds run (API 1 and 2 only), and held again once unloaded.</summary>
    public long ReleasedLoaded, HeldAgain;
    readonly HashSet<int> _released = [];
    readonly HashSet<int> _walked = [];

    /// <summary>Legs ordered to loaded squads.</summary>
    public long Marched;
    readonly HashSet<int> _arrived = [];

    /// <summary>Steers left before a band that was in a fight is ordered on again; and the fights that took orders off a squad.</summary>
    readonly Dictionary<int, int> _calm = [];
    public const int CalmSteers = 5;
    public long StoodDown;
    /// <summary>Walk orders given again between syncs to a marching squad in view.</summary>
    public long Renewed;

    /// <summary>
    /// Runs about once a second, between syncs. An order beats every goal of a character's own mind, helping a squad mate included, so while
    /// anyone of a squad in view fights, nobody of it walks on for us (0.9.2: before, the others finished their leg first). Only taking the
    /// orders off is not enough: they missed the attack, and a mate with one attacker weighs less than their own patrol (live run 2026-12-23,
    /// 1 or 2 of 15 fought), so they are told to protect it. After <see cref="CalmSteers"/> calm steers a marching band walks on.
    /// </summary>
    public void Steer(World w, ISquadHost host)
    {
        foreach (int gone in _calm.Keys.Where(k => !_squadOf.ContainsKey(k)).ToList()) _calm.Remove(gone);
        foreach (var (bandId, squad) in _squadOf)
        {
            if (!host.Loaded(squad)) { _calm.Remove(bandId); continue; }
            if (host.Fighting(squad))
            {
                if (_calm.TryAdd(bandId, CalmSteers)) StoodDown++;
                _calm[bandId] = CalmSteers;
                host.Defend(squad);
            }
            else if (_calm.TryGetValue(bandId, out int left))
            {
                if (left > 1) { _calm[bandId] = left - 1; continue; }
                _calm.Remove(bandId);
                host.StandDown(squad);
                if (!host.HoldStopsLoaded && w.FindBand(bandId) is { Alive: true, State: BandState.Moving or BandState.Retreat } b && host.March(squad, b.TargetPos)) Marched++;
                else if (w.FindBand(bandId) is { Alive: true } camp) KeepCamp(w, host, camp, squad);
            }
            else if (_walked.Contains(bandId) && !_camps.Contains(bandId) && !host.HoldStopsLoaded
                     && w.FindBand(bandId) is { Alive: true, State: BandState.Moving or BandState.Retreat } on && host.March(squad, on.TargetPos))
            {
                // a marching squad in view gets its walk order again at every steer, not only at each sync: a squad whose record has a
                // patrol of its own (Cannibal raid 1, game run 2026-12-26) walked back between the orders and never arrived
                Renewed++;
            }
        }
    }

    /// <summary>Whether the game could take squads back at the last sync.</summary>
    public bool CanGiveBack;

    /// <summary>
    /// Why no band was handed over (each sync counts one reason): nobody of the player's, the cap reached, no marching invader or patrol,
    /// none with a squad template, none in the ring (too far or too near), the game refused the spawn.
    /// </summary>
    public long Syncs, NoPlayers, AtCap, NoMarching, NoTemplate, OutOfRing, SpawnRefused;

    /// <summary>The nearest marching band with a template to the player's people at the last sync (world units; NaN when none).</summary>
    public float Nearest = float.NaN;

    public IReadOnlyDictionary<int, int> SquadOf => _squadOf;

    public static string TagOf(Band b) => TagPrefix + b.Id.ToString(CultureInfo.InvariantCulture);

    public static int BandOf(string tag) =>
        tag.StartsWith(TagPrefix, StringComparison.Ordinal) && int.TryParse(tag.AsSpan(TagPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            ? id : -1;

    /// <summary>
    /// One sync: find the squads again (first sync after a start or load), follow the handed-over bands' squads, hand over new ones.
    /// </summary>
    IReadOnlyList<Vector2> _players = [];
    World? _world;

    /// <summary>The point <paramref name="distance"/> from a place on the side a band stands (east of it when the band is on top of it).</summary>
    public static Vector2 CampPoint(Vector2 place, Vector2 band, float distance)
    {
        var d = band - place;
        float len = d.Length();
        return len > 1.0f && float.IsFinite(len) ? place + d / len * distance : place + new Vector2(distance, 0);
    }

    public void Sync(World w, ISquadHost host, IReadOnlyList<Vector2> players)
    {
        Syncs++;
        _world = w;
        _players = players;
        CanGiveBack = host.CanGiveBack;
        if (!_relinked) Relink(w, host);
        Follow(w, host);
        KeepShared(host);
        HandOver(w, host, players);
        Gate?.EndSync(w);
    }

    void Relink(World w, ISquadHost host)
    {
        _relinked = true;
        _squadOf.Clear();
        _camps.Clear();
        foreach (var (squad, tag) in host.Tagged())
        {
            int band = BandOf(tag);
            if (w.FindBand(band) is { Alive: true, External: true } b)
            {
                _squadOf[b.Id] = squad;
                _bands[b.Id] = b;
                _goalOf[b.Id] = b.TargetPos;
                host.SetHeld(squad, true);                          // an unnamed hold isn't saved: hold and send it again after a load
                if (IsCampNow(b) && _camps.Count < Cfg.MaxSiegeCamps) _camps.Add(b.Id);   // a camp stays where the save has it
                else host.Send(squad, b.TargetPos);
                Relinked++;
            }
        }

        // an external band whose squad the save no longer has was beaten (the game removes a squad whose members all died): never re-place it
        foreach (var b in w.Bands.Where(x => x.Alive && x.External && !_squadOf.ContainsKey(x.Id)).ToList()) Lose(w, b);
    }

    void Follow(World w, ISquadHost host)
    {
        foreach (int gone in _campAt.Keys.Where(k => !_camps.Contains(k)).ToList()) _campAt.Remove(gone);
        _assaulting.RemoveWhere(k => !_camps.Contains(k));
        foreach (int gone in _campSince.Keys.Where(k => !_camps.Contains(k)).ToList()) _campSince.Remove(gone);
        foreach (var (bandId, squad) in _squadOf.ToList())
        {
            if (w.FindBand(bandId) is not { Alive: true } b) { Dismiss(host, bandId, squad); continue; }
            if (host.Look(squad) is not { Dead: false } s || s.Size <= 0) { Lose(w, b); continue; }
            b.Size = Math.Min(b.Size, s.Size);
            b.Pos = s.Pos;
            float d = _players.Count > 0 ? _players.Min(p => Vector2.Distance(p, b.Pos)) : float.MaxValue;
            if (host.HoldStopsLoaded) LetLoadedAct(host, b, squad);
            if (IsCampNow(b) && !_camps.Contains(bandId) && _camps.Count < Cfg.MaxSiegeCamps)
            {
                // a marching squad reached its siege: from here it is a camp, and its place on the roads is free for the next band
                _camps.Add(bandId);
                CampsFromMarch++;
                Shared?.Release(bandId);
                Gate?.Gone(b);
            }

            // a camp is judged from its siege line too: the hand-over measured from there, and a camp on the far side of the town from the
            // player's people stood past the give-back distance, so it was taken away and made again every few syncs (run of 2026-12-26: 12 camps
            // made for 3 bands)
            if (_camps.Contains(bandId) && b.State == BandState.Siege && _players.Count > 0 && w.PlaceById(b.Target) is { } town)
            {
                var line = CampPoint(town.Pos, b.Pos, w.GetModule("warfare") is Modules.Warfare wf0 ? wf0.Cfg.SiegeOffset : 1000);
                d = MathF.Min(d, _players.Min(p => Vector2.Distance(p, line)));
            }

            if (CanGiveBack && TryGiveBack(host, b, squad, d)) continue;
            if (_camps.Contains(bandId))
            {
                if (b.State == BandState.Siege) { KeepCamp(w, host, b, squad); continue; }
                _camps.Remove(bandId);
                _campSince.Remove(bandId);
                _campAt.Remove(bandId);                              // the siege is over: it marches on as the band does
                _assaulting.Remove(bandId);
            }

            if (!_camps.Contains(bandId)) Gate?.InGame(w, b, d <= Cfg.HandOverRadius);
            // a raid party at the place it hit stays in it: its squad's own patrol walked it off (game run of 2026-12-27: the Berserkers settled
            // 2,200 from Last Stand, patrolled away and never met a defender)
            if (!host.HoldStopsLoaded && Cfg.Raids.Contains(b.Owner) && b.State == BandState.Settled
                && w.PlaceById(b.Target) is { Owner: >= 0 } hit && hit.Owner != b.Faction)
            {
                if (host.Loaded(squad))
                {
                    if (!_calm.ContainsKey(bandId) && host.Gather(squad, hit.Pos, Cfg.CampLoose)) RaidGathered++;
                }
                else if (_goalOf.GetValueOrDefault(bandId) != hit.Pos)
                {
                    host.Send(squad, hit.Pos);
                    _goalOf[bandId] = hit.Pos;
                }

                continue;
            }

            if (!host.HoldStopsLoaded && b.State is (BandState.Moving or BandState.Retreat))
            {
                if (host.Loaded(squad))
                {
                    _walked.Add(bandId);
                    if (!_calm.ContainsKey(bandId) && host.March(squad, b.TargetPos)) Marched++;
                    continue;
                }

                if (_walked.Remove(bandId)) host.Send(squad, b.TargetPos);     // a stand-in again: its road starts from here, so it is sent again
            }

            if (_released.Contains(bandId)) continue;              // loaded and its own: no off-screen goal to send
            if (_goalOf.GetValueOrDefault(bandId) != b.TargetPos && b.State is BandState.Moving or BandState.Retreat)
            {
                host.Send(squad, b.TargetPos);
                _goalOf[bandId] = b.TargetPos;
            }
        }
    }

    /// <summary>
    /// On API 1 and 2 a held squad that loads would stand still until the mod walked its members (the 2026-11-21 runs: four squads near
    /// Stack "in the game now" for 26 days, never in a fight). So while it is loaded it is released and its members' own minds run (they
    /// fight what they meet); once it is a stand-in again it is held and sent to its band's goal.
    /// </summary>
    void LetLoadedAct(ISquadHost host, Band b, int squad)
    {
        bool loaded = host.Loaded(squad);
        if (loaded && _released.Add(b.Id))
        {
            host.SetHeld(squad, false);
            ReleasedLoaded++;
        }
        else if (!loaded && _released.Remove(b.Id))
        {
            host.SetHeld(squad, true);
            host.Send(squad, b.TargetPos);
            _goalOf[b.Id] = b.TargetPos;
            HeldAgain++;
        }
    }

    bool TryGiveBack(ISquadHost host, Band b, int squad, float nearest)
    {
        var w0 = _world;
        int far = nearest > Cfg.GiveBackRadius ? _farFor.GetValueOrDefault(b.Id) + 1 : 0;
        _farFor[b.Id] = far;
        // a camp at its siege is where it should be: it goes back only when the player's people have left (it would be gone when they walk up)
        bool atGoal = (_arrived.Contains(b.Id) || Vector2.Distance(b.Pos, b.TargetPos) <= Cfg.GoalRadius) && !host.Loaded(squad) && !(_camps.Contains(b.Id) && b.State == BandState.Siege);
        if (far < Cfg.FarSyncs && !atGoal) return false;
        if (!host.GiveBack(squad))
        {
            GiveBackRefused++;
            return false;
        }

        if (atGoal) GivenBackAtGoal++;
        else GivenBackFar++;
        _squadOf.Remove(b.Id);
        _goalOf.Remove(b.Id);
        _farFor.Remove(b.Id);
        _released.Remove(b.Id);
        _walked.Remove(b.Id);
        _arrived.Remove(b.Id);
        bool camp = _camps.Remove(b.Id);
        if (!camp) _cooldownUntil[b.Id] = Syncs + Cfg.CooldownSyncs;   // a camp comes back as soon as the player's people do
        Shared?.Release(b.Id);
        b.External = false;                                    // the band walks on in the simulation from where its squad was
        if (camp && b.State == BandState.Siege && w0 != null && w0.PlaceById(b.Target) is { } at) b.Pos = CampPoint(at.Pos, b.Pos, w0.GetModule("warfare") is Modules.Warfare wf ? wf.Cfg.SiegeOffset : 1000);
        Gate?.Gone(b);
        return true;
    }

    /// <summary>
    /// Handles a platoon notice from Meitou 0.40.0's <c>IPlatoonObserver</c> for a Dustlife-tagged platoon: immediate removal when beaten
    /// or despawned externally, and off-screen arrival tracking.
    /// </summary>
    public void OnPlatoonEvent(World w, int platoonId, string tag, Meitou.Simulation.Factions.PlatoonEvent kind, Meitou.Simulation.Factions.PlatoonGone gone)
    {
        int bandId = BandOf(tag);
        if (bandId < 0) return;
        if (!_squadOf.TryGetValue(bandId, out int tracked) || tracked != platoonId) return;

        if (kind == Meitou.Simulation.Factions.PlatoonEvent.Arrived)
        {
            ArrivedNotices++;
            _arrived.Add(bandId);
        }
        else if (kind == Meitou.Simulation.Factions.PlatoonEvent.Removed && gone != Meitou.Simulation.Factions.PlatoonGone.ByMod)
        {
            RemovedNotices++;
            if (w.FindBand(bandId) is { Alive: true } b) Lose(w, b);
            else { _squadOf.Remove(bandId); _camps.Remove(bandId); _arrived.Remove(bandId); Shared?.Release(bandId); }
        }
    }

    /// <summary>
    /// The band is gone from the war but its squad stands (a supply column that delivered): taken out of the game when nobody can see it, else
    /// let go as an ordinary squad of its faction.
    /// </summary>
    void Dismiss(ISquadHost host, int bandId, int squad)
    {
        _squadOf.Remove(bandId);
        _camps.Remove(bandId);
        _goalOf.Remove(bandId);
        _farFor.Remove(bandId);
        _released.Remove(bandId);
        _walked.Remove(bandId);
        _arrived.Remove(bandId);
        Dismissed++;
        if (_bands.Remove(bandId, out var band)) Gate?.Gone(band);
        bool stands = host.Look(squad) is { Dead: false };
        if (stands && host.Loaded(squad) && Shared?.Holds(bandId) == true) _leaving[bandId] = squad;
        else Shared?.Release(bandId);
        if (!stands) return;
        if (!host.Loaded(squad) && host.CanGiveBack && host.GiveBack(squad)) return;
        host.SetHeld(squad, false);
    }

    void Lose(World w, Band b)
    {
        _squadOf.Remove(b.Id);
        _camps.Remove(b.Id);
        _goalOf.Remove(b.Id);
        _farFor.Remove(b.Id);
        _bands.Remove(b.Id);
        _released.Remove(b.Id);
        _walked.Remove(b.Id);
        _arrived.Remove(b.Id);
        LostWithSquad++;
        Shared?.Release(b.Id);
        Gate?.Gone(b);
        w.Kill(b);
    }

    void HandOver(World w, ISquadHost host, IReadOnlyList<Vector2> players)
    {
        if (players.Count == 0)
        {
            NoPlayers++;
            return;
        }

        if (Cfg.SiegeCamps) HandOverCamp(w, host, players);
        if (_squadOf.Count - _camps.Count >= Cfg.MaxSquads)
        {
            AtCap++;
            return;
        }

        var ring = new List<(float D, Band B)>();
        float nearest = float.NaN;
        bool marching = false, templated = false;
        foreach (var b in w.Bands)
        {
            if (!b.Alive || b.External || !Cfg.Wars.Contains(b.Owner) || b.State != BandState.Moving || b.Role is not (BandRole.Invader or BandRole.Patrol or BandRole.Traveller)) continue;
            if (_cooldownUntil.TryGetValue(b.Id, out long until) && Syncs <= until) continue;
            marching = true;
            if (Cfg.TemplateFor(b.Owner, w.Factions[b.Faction].Key, b.Role == BandRole.Invader) == null) continue;
            templated = true;
            float d = players.Min(p => Vector2.Distance(p, b.Pos));
            if (!(d >= nearest)) nearest = d;
            if (d > Cfg.HandOverRadius || d < Cfg.MinRadius) continue;
            ring.Add((d, b));
        }

        Nearest = nearest;
        if (ring.Count == 0)
        {
            if (!marching) NoMarching++;
            else if (!templated) NoTemplate++;
            else OutOfRing++;
            return;
        }

        if (Pick(w, ring) is not { } pick) return;

        string template = Cfg.TemplateFor(pick.Owner, w.Factions[pick.Faction].Key, pick.Role == BandRole.Invader)!;      // Pick lets none without one through
        int squad = host.Spawn(pick.Faction, template, pick.Home, pick.Pos, pick.TargetPos, TagOf(pick));
        if (squad < 0)
        {
            SpawnRefused++;
            Shared?.Release(pick.Id);
            Gate?.Gone(pick);                                  // a win the gate gave for a squad that never came: give it back now
            return;
        }

        pick.External = true;
        _squadOf[pick.Id] = squad;
        _bands[pick.Id] = pick;
        _goalOf[pick.Id] = pick.TargetPos;
        HandedOver++;
    }

    /// <summary>
    /// One besieging band in the ring becomes a real camp outside its place (the nearest to the player's people first; one a sync, so a siege
    /// near the player fills up band by band). No gate and no shared squad is asked: see <see cref="SquadConfig.SiegeCamps"/>.
    /// </summary>
    void HandOverCamp(World w, ISquadHost host, IReadOnlyList<Vector2> players)
    {
        Band? pick = null;
        float best = float.MaxValue;
        foreach (var b in w.Bands)
        {
            if (!b.Alive || b.External || !Cfg.Wars.Contains(b.Owner) || b.State != BandState.Siege || b.Role != BandRole.Invader) continue;
            if (Cfg.TemplateFor(b.Owner, w.Factions[b.Faction].Key, true) == null || w.PlaceById(b.Target) is null) continue;
            float d = players.Min(p => Vector2.Distance(p, b.Pos));
            if (d > Cfg.HandOverRadius || d < Cfg.MinRadius) continue;
            if (d < best || (d == best && pick != null && b.Id < pick.Id)) (best, pick) = (d, b);
        }

        if (pick == null) return;
        if (_camps.Count >= Cfg.MaxSiegeCamps)
        {
            AtCampCap++;
            return;
        }

        var camp = CampPoint(w.PlaceById(pick.Target)!.Pos, pick.Pos, Cfg.CampDistanceFor(pick.Owner));
        if (players.Min(p => Vector2.Distance(p, camp)) < Cfg.MinRadius) return;       // never spawned in view
        int squad = host.Spawn(pick.Faction, Cfg.TemplateFor(pick.Owner, w.Factions[pick.Faction].Key, true)!, pick.Home, camp, camp, TagOf(pick));
        if (squad < 0)
        {
            SpawnRefused++;
            return;
        }

        pick.External = true;
        _squadOf[pick.Id] = squad;
        _bands[pick.Id] = pick;
        _goalOf[pick.Id] = pick.TargetPos;
        _camps.Add(pick.Id);
        _campAt[pick.Id] = camp;
        _goalOf[pick.Id] = camp;
        CampsHandedOver++;
    }

    /// <summary>
    /// The nearest band in the ring that the gate lets go; a band it holds back waits its turn and the next one is asked, so a hostile band
    /// waiting for Rivalry Core doesn't keep a band that needs nothing from coming. Null when the gate held them all, or none of the squads all
    /// mods share is free: that is asked first, so a band that can't come anyway takes no turn at the gate.
    /// </summary>
    Band? Pick(World w, List<(float D, Band B)> ring)
    {
        foreach (var (_, b) in ring.OrderBy(r => r.D).ThenBy(r => r.B.Id))
        {
            if (Shared?.Claim(b.Id) == false)
            {
                HeldByShared++;
                return null;
            }

            if (Gate == null || Gate.MayHandOver(w, b)) return b;

            Shared?.Release(b.Id);
            HeldByGate++;
        }

        return null;
    }

    string GiveBackText() => CanGiveBack
        ? FormattableString.Invariant($"{GivenBackFar + GivenBackAtGoal} given back ({GivenBackFar} far from the player, {GivenBackAtGoal} at their goal), {GiveBackRefused} refused")
        : "none given back (this Meitou can't take a squad back)";

    string LoadedText() => FormattableString.Invariant($"{ReleasedLoaded} let loose while loaded, {HeldAgain} held again");

    /// <summary>The shared squads for the log and the console; "" without them.</summary>
    public string SharedText() => Shared is not { } shared ? "" : FormattableString.Invariant(
        $"{_squadOf.Keys.Count(shared.Holds) + _leaving.Count} of the {(shared.Cap < 0 ? "?" : shared.Cap)} squads all mods share, {WithoutShared} over it, {HeldByShared} hand-overs waited for one");

    /// <summary>One line for the log: what the hand-over did and why it didn't.</summary>
    public string Summary(string? refusal)
    {
        string near = float.IsNaN(Nearest) ? "none" : Nearest.ToString("0", CultureInfo.InvariantCulture);
        string last = string.IsNullOrEmpty(refusal) ? "" : " (last: " + refusal + ")";
        return FormattableString.Invariant(
            $"real squads: {HandedOver} handed over, {CampsHandedOver + CampsFromMarch} siege camps ({_camps.Count} now, {CampGathered} legs back to camp, {RaidGathered} legs into a raided place, {CampAssaults} sent in at a place ready to fall, {MinorCampAssaults} of them minor-war camps after {Cfg.MinorCampHours:0.#} h), {_squadOf.Count} in the game now, {LostWithSquad} lost with their squad, {Dismissed} done, {Marched} legs walked in view, {Renewed} walk orders renewed between syncs, {StoodDown} fights joined, {Relinked} found again, {GiveBackText()}, {LoadedText()}; of {Syncs} syncs: {NoPlayers} with none of the player's people, {AtCap} at the cap of {Cfg.MaxSquads}, {NoMarching} with no band marching, {NoTemplate} with no squad template, {OutOfRing} with none {Cfg.MinRadius:0} to {Cfg.HandOverRadius:0} away (nearest {near}), {SpawnRefused} spawns refused{last}, {HeldByGate} held back by the shared limits")
            + (Shared == null ? "" : "; War Orchestration: " + SharedText());
    }
}
