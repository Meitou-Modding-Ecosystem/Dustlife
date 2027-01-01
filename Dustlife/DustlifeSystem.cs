// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace Dustlife;

/// <summary>
/// Dustlife's world system, one per game world (each new game and load builds it afresh), at the end of the tick. It builds the war
/// from the game's own towns, factions and roads, runs it on the game's clock off screen, syncs town changes and real town overrides,
/// damages/ruins and restores town buildings through Meitou 0.40.0's <c>FixtureRegistry</c>, rehomes defeated garrisons, keeps everything
/// in the save and state hash, and hands marching bands near the player to the game as real squads.
/// </summary>
public sealed partial class DustlifeSystem(PopulationData data, PopulationSystem? population, DustlifeSettings settings, Action<string> log, object? rivalry = null, PzaSwitch? admin = null,
    WarOrchestrationLink? shared = null)
    : ITickSystem, IWorldReady, IModSaveData, IStateHashed, ITownLifecycleObserver, ITownBuildingObserver, ITownSwitchObserver, IPlatoonObserver, Meitou.Simulation.Trading.ITradeObserver
{
    Squads? _squads;
    EngineSquads? _host;
    EngineTownImpact? _impactHost;
    EngineTownOverrides? _overrideHost;
    Dictionary<int, int>? _siteOfPlace;
    Dictionary<int, int>? _placeOfSite;
    Core.World? _war;
    /// <summary>A new world clears the API at once, Dustlife on or off (a disabled world must not show the last world's war).</summary>
    readonly long _generation = NewWorld(shared);

    /// <summary>War Orchestration keeps claims for as long as the game runs: the last world's go back here, before this one's squads claim.</summary>
    static long NewWorld(WarOrchestrationLink? shared)
    {
        shared?.ReleaseAll();
        return DustlifeApi.NewWorld();
    }

    GameRelations? _rel;
    readonly TownWatch _watch = new();
    TownImpact _impact = new();
    TownOverrides _overrides = new();
    WastelandLink _twr = new();
    ComposerLink _composer = new();
    OutlawLink _outlaws = new();
    readonly SupplyLinesLink _supply = new();
    readonly ChronicleLink _chronicle = new();
    RivalryLink? _rivalry;
    readonly LateBind _twrBind = new(), _composerBind = new();
    bool _supplySaid;
    /// <summary>How often the squads in view are looked at for a fight (ticks).</summary>
    const long SteerTicks = 60;
    long _lastSteer = long.MinValue / 2;
    int _summaryDay = -1;
    int _clans = 1;
    IReadOnlySet<int> _clanSet = new HashSet<int>();
    long _newsSeq;
    byte[]? _pendingSave;
    bool _failed;

    /// <summary>
    /// The war, once built (null before the first tick or world ready).
    /// </summary>
    public Core.World? War => _war;

    public void Ready(Meitou.Simulation.World world, bool fromSave)
    {
        if (!settings.Enabled || admin?.Off == true || _failed) return;
        if (_war == null) Start(world);
        // Towns that already switched stay held even with takeovers off (the default since 0.9.1), or a 0.9.0 save's towns could flip back.
        if (_war != null && _overrideHost != null && _siteOfPlace != null)
            _overrides.ReapplyHolds(_war, _overrideHost, _siteOfPlace);
    }

    public void TownLoaded(Meitou.Simulation.World world, in TownSiteNotice notice) => _impact.OnTownLoaded(notice.Site);

    public void TownUnloading(Meitou.Simulation.World world, in TownSiteNotice notice) => _impact.OnTownUnloading(notice.Site);

    public void BuildingDamaged(Meitou.Simulation.World world, in TownBuildingDamage damage) => _impact.OnExternalDamage();

    public void BuildingRuinChanged(Meitou.Simulation.World world, in TownBuildingRuin ruin) => _impact.OnExternalRuin();

    public void TownSwitched(Meitou.Simulation.World world, in TownSwitch change)
    {
        if (_war == null || _rel == null || _overrideHost == null || _siteOfPlace == null || _placeOfSite == null) return;
        bool ours = _overrides.OnTownSwitched(_war, change.Site, change.Homeless, _overrideHost, _siteOfPlace, _placeOfSite, _rel.GameIndex);
        if (ours) _watch.Prime(GameSource.Versions(data));
    }

    public void PlatoonChanged(Meitou.Simulation.World world, in PlatoonNotice notice)
    {
        if (_war == null || _squads == null) return;
        if (!notice.Platoon.ModTag.StartsWith(Squads.TagPrefix, StringComparison.Ordinal)) return;
        _squads.OnPlatoonEvent(_war, notice.Platoon.Id, notice.Platoon.ModTag, notice.Kind, notice.Gone);
    }

    public void SlowWorld(Meitou.Simulation.World world)
    {
        if (admin?.Off == true && _squads != null && _host != null && world.Tick - _lastSteer is >= SteerTicks or < 0)
        {
            _lastSteer = world.Tick;
            _squads.Idle(_host);
        }

        if (!settings.Enabled || admin?.Off == true || _failed) return;
        if (_war == null) Start(world);
        if (_war == null || _rel == null) return;

        var towns = GameSource.Versions(data).ToList();
        _watch.Poll(_war, towns, _rel);
        _war.PlayerPos.Clear();
        var clans = GameSource.PlayerFactions(world, data.Relations.PlayerFaction);
        _clanSet = clans;
        _rel.Clans = clans;
        if (clans.Count != _clans)
        {
            if (clans.Count > 1 || _clans > 1) log($"multiplayer: war bands now come near {clans.Count} player clans");
            _clans = clans.Count;
        }
        _war.PlayerPos.AddRange(GameSource.PlayerPositions(world, clans));
        if (SwampState.Of(_war) is { } swamp && swamp.Set(_war, GameSource.SwampHot(data)))
            log(swamp.Hot ? "the Swamp: Shark has a new boss, and the clans go to war over the turf" : "the Swamp: no boss is left in Shark, and the clans' war ends");
        int steps = _war.Advance(world.GameHours, _rel);
        if (steps > 0 && _squads != null && _host != null)
        {
            if (_rivalry != null) _squads.Gate = _rivalry.Bind(world) ? _rivalry : null;
            if (shared is { Linked: false }) _squads.Shared = null;       // never there, or a call failed (said in the log)
            _squads.Sync(_war, _host, _war.PlayerPos);
        }

        if (_squads != null && _host != null && world.Tick - _lastSteer is >= SteerTicks or < 0)
        {
            _lastSteer = world.Tick;
            _squads.Steer(_war, _host);
        }

        var fresh = DrainFreshEvents();
        if (settings.NewsOnScreen) ScreenNews(world, fresh);
        if ((settings.TownDamage || settings.TownRestoration) && _impactHost != null && _siteOfPlace != null)
            _impact.Step(_war, fresh, _impactHost, _siteOfPlace, _rel.GameIndex, settings.TownDamage, settings.TownRestoration, _supply.Running);
        if (settings.TownTakeovers && _overrideHost != null && _siteOfPlace != null)
            _overrides.Step(_war, fresh, _overrideHost, _siteOfPlace, log);

        if (steps > 0 && settings.OutlawStrikes && _outlaws.Step(_war, _war.Now) is { } struck) log(struck);
        if (steps > 0) DustlifeView.Publish(DustlifeView.Capture(_war));
        StepPlans(world, clans, fresh);
        Links(world.GameHours);
        _chronicle.Sync(_war);
        News(fresh);
        Summary(world.GameHours);
    }

    /// <summary>Once a game day, what the hand-over, town impact, takeovers and links did.</summary>
    void Summary(double hours)
    {
        int day = (int)(hours / 24);
        if (day == _summaryDay) return;
        bool first = _summaryDay < 0;
        _summaryDay = day;
        if (first) return;
        string squads = _squads == null
            ? (settings.RealSquads ? "real squads: off (the game's population system was not found)" : "real squads: off (setting)")
            : _squads.Summary(_host?.LastRefusal);
        log($"day {day}: {squads}");
        if (settings.NewsOnScreen) log($"day {day}: war news on screen: {NewsShown} lines shown, {NewsHeldBack} held back (at most {NewsPerStep} a step); of {NewsRead} events read, {NewsTooFar} too small or too far, {NewsNoText} without a sentence");
        if (settings.MinorWars && _war != null)
            foreach (var t in Game.MinorTheatres.All)
            {
                var m = _war.GetModule(t.Name) as Modules.Warfare;
                string held = string.Join(", ", t.Factions.Select(k => _war.FindFaction(k)).Where(f => f >= 0)
                    .Select(f => $"{_war.Factions[f].Name} {_war.Places.Count(p => p.Owner == f && t.Holds(p.Pos))}"));
                log($"day {day}: minor war {t.Name}: {(m == null ? "not running" : $"{m.Fired.Captures} places taken, {_war.Bands.Count(x => x.Alive && x.Owner == t.Name)} bands")}; places held: {held}");
            }
        if (settings.WarPlans || settings.SiegeSupply) log($"day {day}: {PlansSummary()}");
        if (settings.TownDamage || settings.TownRestoration) log($"day {day}: {_impact.Summary()}{(settings.TownRestoration && _supply.Running ? "; Supply Lines rebuilds the ruins, Dustlife only repairs towns" : "")}");
        if (settings.TownTakeovers) log($"day {day}: {_overrides.Summary()}");
        if (_rivalry != null) log($"day {day}: {_rivalry.Summary(hours)}");
        else if (settings.RivalryLimits) log($"day {day}: Rivalry Core: {(rivalry == null ? "not loaded" : "linked once real squads start")} (Dustlife's own squad cap only)");
        if (settings.WastelandNews)
            log($"day {day}: The Wasteland Remembers: {(_twr.Bound ? "linked" : "not found")}, {_twr.Sent} sent, {_twr.Refused} refused (repeats), {_twr.Capped} held back, {_twr.Failed} failed");
        if (settings.ComposerBeats)
            log($"day {day}: {_composer.Summary()}");
        if (settings.SupplyLinesEconomy)
            log($"day {day}: {_supply.Summary()}");
        if (settings.OutlawStrikes) log($"day {day}: {_outlaws.Summary()}");
    }

    /// <summary>
    /// Builds the war from the game's data: from the save when the load gave one, else a new war seeded from the world's seed.
    /// </summary>
    void Start(Meitou.Simulation.World world)
    {
        DustlifeApi.Attach(null);
        DustlifeView.Publish(null);
        try
        {
            (_war, _rel) = GameSource.Build(data, settings);
            bool loaded = false;
            if (_pendingSave != null)
            {
                try
                {
                    var ms = new MemoryStream(_pendingSave);
                    var map = WorldSave.Read(_war, ms);
                    loaded = true;
                    var kept = ReadLink(ms);
                    log($"war loaded: {_war.Bands.Count} bands, {map.MissingPlaces} saved places and {map.MissingFactions} factions no longer in the world, {kept.Overruns} overruns, {kept.TownImpactCount} town wear, {kept.TownOverrideCount} town takeovers");
                }
                catch (InvalidDataException e)
                {
                    log($"the save's war could not be read ({e.Message}): a new war starts");
                    (_war, _rel) = GameSource.Build(data, settings);
                    _impact.Clear();
                    _overrides.Clear();
                }

                _pendingSave = null;
            }

            if (loaded && settings.MinorWars)
            {
                // the ground is set again at every load: a save from before the minor wars has none, and setting it twice changes nothing
                int ground = Game.MinorTheatres.All.Sum(t => t.Apply(_war));
                log($"minor faction wars: {ground} places are their factions' seats");
            }

            if (loaded && SwampState.Of(_war) is { Loaded: false })
            {
                int turf = SwampTheatre.Apply(_war);                         // a save from before the Swamp theatre: set its turf now
                log($"the Swamp gang war is new to this save: {turf} turf places set");
            }

            _war.Text = DustlifeText.War();                                  // the news in the game's language
            if (!loaded)
            {
                _war.Rng.State = world.Seed == 0 ? 0x9E3779B97F4A7C15UL : world.Seed ^ 0xD057_11FE_0000_0001UL;
                _war.StartNew();
                _war.Advance(world.GameHours, _rel);                         // the clock starts at the game's hour
                log($"a new war: {_war.Factions.Count} factions, {_war.Places.Count} places, {_war.Roads?.All.Count ?? 0} roads, {_war.Bands.Count} bands");
            }

            _watch.Prime(GameSource.Versions(data));
            if (settings.SupplyLinesEconomy && Economy.Of(_war) is { } eco)
            {
                eco.External = _supply;
                if (_supply.Active && !_supplySaid)
                {
                    _supplySaid = true;
                    log("linked to PZA's Supply Lines: warbands draw food and arms from Supply Lines' per-place stock");
                }
            }
            DustlifeApi.Attach(_war);
            DustlifeView.Publish(DustlifeView.Capture(_war));
            _siteOfPlace = GameSource.SiteOfPlace(data, _war);
            _placeOfSite = _siteOfPlace.ToDictionary(p => p.Value, p => p.Key);
            _impactHost = new EngineTownImpact(world, data);
            if (population != null) _overrideHost = new EngineTownOverrides(world, data, population);
            if (settings.RealSquads && population != null)
            {
                bool limited = shared?.Find(world.SystemsOf<object>()) == true;
                if (limited) log($"War Orchestration found: war bands near you count toward its {shared!.Cap} real squads shared by all mods");
                var squadCfg = Lore.Squads();
                squadCfg.SiegeCamps = settings.SiegeCamps;
                if (settings.ModdedFactions)
                {
                    foreach (string key in GameSource.ModdedWarFactions(data, GameSource.Factions(data)))
                    {
                        if (squadCfg.Templates.ContainsKey(key)) continue;
                        if (GameSource.WarTemplates(data, key) is { } t) squadCfg.Templates[key] = t;
                        string name = _war.FindFaction(key) is >= 0 and var fi ? _war.Factions[fi].Name : key;
                        log(squadCfg.Templates.ContainsKey(key)
                            ? $"modded faction {name} joins the war; its real squads: {squadCfg.Templates[key].Invader} (attack), {squadCfg.Templates[key].Patrol} (patrol)"
                            : $"modded faction {name} joins the war off screen only: it has no roaming squad to use for real squads near you");
                    }
                }

                if (settings.MinorWars)
                {
                    // a minor war's crews near you are its factions' own roaming squads; a faction without one fights off screen only
                    foreach (var t in Game.MinorTheatres.All)
                    {
                        squadCfg.Wars.Add(t.Name);
                        foreach (string key in t.Factions)
                        {
                            if (!squadCfg.Templates.ContainsKey(key))
                            {
                                if (Game.MinorTheatres.Patrols.TryGetValue(key, out string? patrol) && data.Db.Find(patrol) != null) squadCfg.Templates[key] = (patrol, patrol);
                                else if (GameSource.WarTemplates(data, key) is { } tpl) squadCfg.Templates[key] = tpl;
                            }
                            string name = _war.FindFaction(key) is >= 0 and var fi ? _war.Factions[fi].Name : key;
                            log(squadCfg.Templates.ContainsKey(key)
                                ? $"minor war {t.Name}: {name}'s real squads: {squadCfg.Templates[key].Invader} (attack), {squadCfg.Templates[key].Patrol} (patrol)"
                                : $"minor war {t.Name}: {name} fights off screen only: it has no roaming squad to use for real squads near you");
                        }
                    }
                }

                _squads = new Squads(squadCfg) { Shared = limited ? shared : null };
                _host = new EngineSquads(world, population, _rel.GameIndex, _siteOfPlace);
                _squads.ClaimFound(_war, _host);
                if (_squads.OverShared > 0)
                    log($"War Orchestration: {_squads.OverShared} war bands from the save are over the squads all mods share: they stay, and no new one comes near you before there is room");
                var rel = _rel;
                if (settings.RivalryLimits && rivalry != null)
                    _rivalry = new RivalryLink(rivalry, f => f >= 0 && f < rel.GameIndex.Length ? rel.GameIndex[f] : -1, rel.HostileToPlayer);
            }
            StartPlans(world);
            _newsSeq = _war.Events.Count == 0 ? 0 : _war.Events[^1].Seq;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log($"Dustlife could not start and is off for this world: {e.Message}");
            _war = null;
            _failed = true;
            DustlifeApi.Attach(null);
            DustlifeView.Publish(null);
        }
    }

    /// <summary>The links' sections after the war in the save (<see cref="LinkSave"/>); the war itself is already read.</summary>
    LinkSave.Result ReadLink(MemoryStream ms)
    {
        var kept = LinkSave.Read(ms, _war!, _twr, _outlaws, _impact, _overrides);
        if (kept.Damage != null) log(kept.Damage);
        return kept;
    }

    /// <summary>
    /// Binds the TWR and Composer links on their own clock, news or not (<see cref="LateBind"/>: before 0.7.2 a quiet war never looked, and
    /// the log said "not found" with both mods loaded); says so once when each binds.
    /// </summary>
    void Links(double hours)
    {
        if (settings.WastelandNews && _twrBind.Step(hours, _twr.Bind))
            log("linked to The Wasteland Remembers: war news goes to its news board");
        if (settings.ComposerBeats && _composerBind.Step(hours, _composer.Bind))
            log("linked to PZA's Composer: war beats go to it");
    }

    List<WorldEvent> DrainFreshEvents()
    {
        if (_war == null) return [];
        List<WorldEvent>? fresh = null;
        foreach (var e in _war.Events)
        {
            if (e.Seq <= _newsSeq) continue;
            _newsSeq = e.Seq;
            if (settings.NewsInLog && e.Importance >= 2) log(_war.Say(e));
            (fresh ??= []).Add(e);
        }

        return fresh ?? [];
    }

    /// <summary>How near a smaller event must be to the player's people to be told on screen (world units; about 3 km).</summary>
    const float NewsNear = 30000;
    /// <summary>At most this many lines on screen per step of the war: a burst after a long step never floods the player's notices.</summary>
    const int NewsPerStep = 3;
    internal long NewsShown, NewsHeldBack;
    /// <summary>Why an event was not told: every event read, those too far for their size, those with no sentence. And the last one read.</summary>
    internal long NewsRead, NewsTooFar, NewsNoText;
    internal long NewsSeq => _newsSeq;

    /// <summary>
    /// The war on the player's screen: the bigger events from the whole map, the smaller ones only near the player's people; the Swamp gangs'
    /// fast war only near them too. Every human faction is told (the same line for all in multiplayer).
    /// </summary>
    void ScreenNews(Meitou.Simulation.World world, List<WorldEvent> fresh)
    {
        if (_war == null || fresh.Count == 0) return;
        bool swampHot = SwampState.Of(_war) is { Hot: true };
        int said = 0;
        foreach (var e in fresh)
        {
            NewsRead++;
            bool near = _war.PlayerPos.Count > 0 && _war.NearestPlayerDist(e.Pos) <= NewsNear;
            bool swamp = swampHot && System.Numerics.Vector2.Distance(e.Pos, Game.SwampTheatre.Center) <= Game.SwampTheatre.Radius;
            if (!(near ? e.Importance >= 1 : e.Importance >= 2 && !swamp))
            {
                NewsTooFar++;
                continue;
            }

            if (said >= NewsPerStep)
            {
                NewsHeldBack++;
                continue;
            }

            string text = _war.Say(e);
            if (text.Length == 0)
            {
                NewsNoText++;
                continue;
            }

            world.PostAll(text);
            said++;
            NewsShown++;
        }
    }

    void News(List<WorldEvent> fresh)
    {
        if (_war == null || fresh.Count == 0) return;
        if (settings.WastelandNews)
        {
            _twr.Forward(_war, fresh);
        }

        if (settings.ComposerBeats)
        {
            _composer.Forward(_war, fresh);
        }
    }

    public void Hash(ref StateHasher hasher)
    {
        if (_war == null) return;
        hasher.Add(BitConverter.DoubleToInt64Bits(_war.Now));
        hasher.Add(_war.Rng.State);
        hasher.Add(_war.NameRng.State);
        hasher.Add(_war.Bands.Count);
        foreach (var p in _war.Places) hasher.Add(p.Owner);
        if (WarModule is { } war)
            foreach (var s in war.Ps)
            {
                hasher.Add(s.PlanTarget);
                hasher.Add(s.PlanKnown ? 1 : 0);
                hasher.Add(s.Column);
                hasher.Add(BitConverter.DoubleToInt64Bits(s.Endurance));
            }

        _impact.Hash(ref hasher);
        _overrides.Hash(ref hasher);
    }

    public void Write(Stream stream)
    {
        if (_war == null) return;
        WorldSave.Write(_war, stream);
        _twr.Write(stream, _war);
        _outlaws.Write(stream);
        _impact.Write(stream);
        _overrides.Write(stream);
    }

    /// <summary>
    /// Kept until world ready or the first tick, when the game's data is ready to build the war it loads into.
    /// </summary>
    public void Read(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        _pendingSave = ms.ToArray();
    }
}

/// <summary>
/// The mod's settings (Settings, Mods page). Read when a world starts: a change takes effect at the next new game or load.
/// </summary>
public sealed class DustlifeSettings
{
    [Setting("Dustlife war", Hint = "The factions' war goes on off screen.")]
    public bool Enabled { get; set; } = true;

    [Setting("Reasons for war", Hint = "Factions take places only for a reason (hunger, revenge, their creed...) and the news says which.")]
    public bool Motives { get; set; } = true;

    [Setting("Cut roads", Hint = "A place whose road home an enemy blocks produces nothing for its faction.")]
    public bool CutRoads { get; set; } = true;

    [Setting("Real squads near you", Hint = "A war band marching near your people becomes the game's own squad of its faction.")]
    public bool RealSquads { get; set; } = true;

    [Setting("Siege camps near you", Hint = "A siege near your people is a real camp outside the town: the besiegers gather there band by band, and walk in when the town is ready to fall. Attack the camp and the siege loses those men. Needs \"Real squads near you\".")]
    public bool SiegeCamps { get; set; } = true;

    [Setting("Siege damage and ruins", Hint = "Sieges and town falls damage and ruin buildings in the real world (never player-owned buildings).")]
    public bool TownDamage { get; set; } = true;

    [Setting("Peacetime town restoration", Hint = "Factions holding a town peacefully gradually repair war damage and stand ruins back up. With PZA's Supply Lines running, it rebuilds mines, farms and ruins from delivered materials instead, and Dustlife only repairs towns.")]
    public bool TownRestoration { get; set; } = true;

    [Setting("Off-screen town takeovers", Hint = "When Dustlife conquers a town off screen, switch it to a matching faction override and rehome its defeated garrison. This changes the town in your save for good (off by default).")]
    public bool TownTakeovers { get; set; }

    [Setting("Modded factions join the war", Hint = "A faction added by another mod that holds a town fights the war too, against the enemies the game gives it. Near you its war bands use that faction's own roaming squads; a faction without any fights off screen only.")]
    public bool ModdedFactions { get; set; } = true;

    [Setting("War plans", Hint = "Attacks on held towns are planned for two to four days. The Shinobi Thieves sell (or lose) copies of the orders: get one and the attack is marked on your map.")]
    public bool WarPlans { get; set; } = true;

    [Setting("Siege supply", Hint = "Besiegers live off supply columns: destroy one and they leave sooner. Food you sell in a besieged town helps it hold out; food you buy there does the opposite.")]
    public bool SiegeSupply { get; set; } = true;

    [Setting("Hub theatre", Hint = "The Shek and the Holy Nation raid each other's mines, farms and ruins round the Hub (a test: off by default).")]
    public bool HubTheatre { get; set; }

    [Setting("Swamp gang war", Hint = "When Big Grim falls and another boss takes Shark, the Swamp's clans fight over each other's villages, fast and small, off screen. The Swamp Ninjas and Red Sabres fight either way. Shark itself is never touched (a test: off by default).")]
    public bool SwampTheatre { get; set; }

    [Setting("Minor faction wars", Hint = "Small wars between minor factions the game's own records name as enemies, fast and off screen: the Reavers, Skeleton Bandits, Crab Raiders and Skin Bandits in the south-east, and Deadcat and the Cannibal Hunters against the Cannibals in the north. Camps change hands, a faction's home is never taken (a test: off by default).")]
    public bool MinorWars { get; set; }

    [Setting("War news for The Wasteland Remembers", Hint = "With The Wasteland Remembers installed, towns near a fight talk about it: places taken, sieges given up, marches and raids.")]
    public bool WastelandNews { get; set; } = true;

    [Setting("Story beats for PZA's Composer", Hint = "With PZA's Composer installed, sieges, falls and marches are proposed as paced story beats.")]
    public bool ComposerBeats { get; set; } = true;

    [Setting("Supply Lines economy", Hint = "With PZA's Supply Lines installed, warbands draw food and arms from Supply Lines' per-place stock instead of Dustlife's bloc buckets.")]
    public bool SupplyLinesEconomy { get; set; } = true;

    [Setting("Rivalry Core's limits", Hint = "With Rivalry Core installed, a war band hostile to you joins its one-hostile-party limit, rest and queue before it becomes a real squad near you.")]
    public bool RivalryLimits { get; set; } = true;

    [Setting("War bands strike outlaw camps", Hint = "With The Wasteland Remembers installed, a war band on its own ground scatters an outlaw camp it walks onto: only outlaws you have heard of, never in their first week, at most once a month, and never killing them (a test: off by default).")]
    public bool OutlawStrikes { get; set; }

    [Setting("War news on screen", Hint = "Tells you the war's events as notices: sieges, places taken and broken sieges from the whole map, marches and raids only near your people.")]
    public bool NewsOnScreen { get; set; } = true;

    [Setting("War news in the log", Hint = "Writes the war's bigger events to the game's log.")]
    public bool NewsInLog { get; set; } = true;

    [Setting("War on the map", Hint = "Shows active sieges, conquered places and marching warbands on the world map.")]
    public bool MapMarkers { get; set; } = true;
}
