// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using GutenStructure.Localisation;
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
    CampSites? _campSites;
    EngineCamps? _campHost;
    Blockade? _blockade;
    EngineBlockade? _blockadeHost;
    LiveSiege? _live;
    EngineLiveSiege? _liveHost;
    Occupation? _occupation;
    EngineOccupation? _occupationHost;
    bool _toldNoTakeover;
    readonly FiefdomLink _fief = new();
    readonly Dictionary<int, FiefTown> _fiefTowns = [];
    readonly Dictionary<int, (int Guards, int Stock)> _fiefCounts = [];
    long _lastFief = -1;
    /// <summary>Ticks between two readings of the player's Fiefdom towns.</summary>
    const long FiefTicks = 300;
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
    readonly HashSet<int> _clansBuf = [];
    IReadOnlySet<int> _clanSet = new HashSet<int>();
    long _newsSeq;
    byte[]? _pendingSave;
    bool _failed;
    bool _townDirty, _impactDirty = true, _overrideUnloadDirty, _playerSampled;
    readonly Dictionary<string, string?> _nestHolders = new(StringComparer.Ordinal);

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

    public void TownLoaded(Meitou.Simulation.World world, in TownSiteNotice notice)
    {
        _impact.OnTownLoaded(notice.Site);
        _impactDirty = true;
        if (_occupation != null && _occupationHost != null && _war != null && _rel != null && _placeOfSite != null)
            _occupation.OnSiteLoaded(_war, _occupationHost, notice.Site, _placeOfSite, _rel.GameIndex);
    }

    public void TownUnloading(Meitou.Simulation.World world, in TownSiteNotice notice)
    {
        _impact.OnTownUnloading(notice.Site);
        _overrideUnloadDirty = true;
    }

    public void BuildingDamaged(Meitou.Simulation.World world, in TownBuildingDamage damage) => _impact.OnExternalDamage();

    public void BuildingRuinChanged(Meitou.Simulation.World world, in TownBuildingRuin ruin) => _impact.OnExternalRuin();

    public void TownSwitched(Meitou.Simulation.World world, in TownSwitch change)
    {
        if (_war == null || _rel == null || _overrideHost == null || _siteOfPlace == null || _placeOfSite == null) return;
        bool ours = _overrides.OnTownSwitched(_war, change.Site, change.Homeless, _overrideHost, _siteOfPlace, _placeOfSite, _rel.GameIndex);
        if (ours) _watch.Prime(GameSource.Versions(data, _nestHolders));
        else _townDirty = true;
    }

    public void PlatoonChanged(Meitou.Simulation.World world, in PlatoonNotice notice)
    {
        if (_war == null || _squads == null) return;
        if (!notice.Platoon.ModTag.StartsWith(Squads.TagPrefix, StringComparison.Ordinal)) return;
        _squads.OnPlatoonEvent(_war, notice.Platoon.Id, notice.Platoon.ModTag, notice.Kind, notice.Gone);
    }

    // Dustlife's own cost, for the daily log line: a long run got four times slower per tick and nobody could say whose work it was
    // (server run of 2026-12-27). Wall time of every call since the last day line.
    long _costTicks, _costWorst, _costCalls;

    public void SlowWorld(Meitou.Simulation.World world)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { Slow(world); }
        finally
        {
            long took = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            _costTicks += took;
            _costCalls++;
            if (took > _costWorst) _costWorst = took;
        }
    }

    void Slow(Meitou.Simulation.World world)
    {
        if (admin?.Off == true && _squads != null && _host != null && world.Tick - _lastSteer is >= SteerTicks or < 0)
        {
            _lastSteer = world.Tick;
            _squads.Idle(_host);
        }

        if (!settings.Enabled || admin?.Off == true || _failed) return;
        if (_war == null) Start(world);
        if (_war == null || _rel == null) return;

        bool steerDue = world.Tick - _lastSteer is >= SteerTicks or < 0;
        bool stepDue = _war.StepDue(world.GameHours);
        bool pollTowns = steerDue || stepDue || _townDirty;
        if (pollTowns)
        {
            _townDirty = false;
            _watch.PollSites(_war, data, _rel, _nestHolders, RegisterMidGameFaction);
            if (SwampState.Of(_war) is { } swamp && swamp.Set(_war, GameSource.SwampHot(data)))
                log(swamp.Hot ? "the Swamp: Shark has a new boss, and the clans go to war over the turf" : "the Swamp: no boss is left in Shark, and the clans' war ends");
        }

        if (pollTowns || !_playerSampled)
        {
            _playerSampled = true;
            GameSource.FillPlayerFactions(world, data.Relations.PlayerFaction, _clansBuf);
            _clanSet = _clansBuf;
            if (_clansBuf.Count != _clans)
            {
                if (_clansBuf.Count > 1 || _clans > 1) log($"multiplayer: war bands now come near {_clansBuf.Count} player clans");
                _clans = _clansBuf.Count;
            }
            GameSource.FillPlayerPositions(world, _clansBuf, _war.PlayerPos);
        }

        FiefdomSync(world);
        int steps = _war.Advance(world.GameHours, _rel);
        if (steps > 0) ThreatNotices(world);
        if (steps > 0 && _squads != null && _host != null)
        {
            if (_rivalry != null) _squads.Gate = _rivalry.Bind(world) ? _rivalry : null;
            if (shared is { Linked: false }) _squads.Shared = null;       // never there, or a call failed (said in the log)
            _squads.Sync(_war, _host, _war.PlayerPos);
            if (_campSites != null && _campHost != null)
            {
                bool could = !_campSites.Unsupported;
                _campSites.Sync(_war, _squads, _campHost);
                if (could && _campSites.Unsupported) log($"camp furniture: this Meitou cannot put it up ({_campHost.LastError}); siege camps stay squads only");
            }
            if (_occupation != null && _occupationHost != null && _siteOfPlace != null)
                _occupation.Sync(_war, _occupationHost, _siteOfPlace, _rel.GameIndex, OccupationTemplate, _war.PlayerPos);
        }

        if (_squads != null && _host != null && steerDue)
        {
            _lastSteer = world.Tick;
            _squads.Steer(_war, _host);
            if (_blockade != null && _blockadeHost != null) _blockade.Step(_war, _squads, _blockadeHost, _rel.HostileToPlayer, ModText.Get, (key, town) => ModText.Format(key, town));
            if (_liveHost != null && Modules.TownThreats.Of(_war) is { } threats)
            {
                // the fight at a player's town, counted in the game: the attackers' real squads against the player's people standing there
                foreach (var (place, town) in _fiefTowns)
                {
                    if (_war.PlaceById(place) is not { Active: true } p || !threats.AttackOn(p).Marched || _war.NearestPlayerDist(p.Pos) > threats.Cfg.NearRadius) continue;
                    int attackers = 0;
                    foreach (var b in _war.Bands)
                        if (b.Alive && b.Owner == threats.Name && b.Target == place && _squads.SquadOf.TryGetValue(b.Id, out int squad))
                            attackers += _liveHost.StandingOf(squad, town.Centre, town.Radius + 300);
                    // the town's defenders: the player's own squads and the town's guards and captain, not its shopkeepers and farmers
                    threats.ReportLive(p, attackers, _liveHost.StandingPlayers(town.Centre, town.Radius + 300, _fief.Civilians(world, town.Key)));
                }
            }

            if (_live != null && _liveHost != null)
            {
                _live.Step(_war, _squads, _liveHost);
                foreach (int id in _live.JustBegan) Notice(world, ModText.Format("The assault on {1} has begun: the besiegers are going in.", _war.Places[id].Name));
                foreach (int id in _live.JustWon) Notice(world, ModText.Format("The besiegers have beaten the defenders of {1}.", _war.Places[id].Name));
            }
            if (_occupation != null && _occupationHost != null) _occupation.Steer(_war, _occupationHost);
        }
        else if (steerDue)
        {
            _lastSteer = world.Tick;
        }

        var fresh = DrainFreshEvents();
        if (settings.NewsOnScreen) ScreenNews(world, fresh);
        if (settings.NewsOnScreen) SiegeNotices(world, fresh);
        if ((settings.TownDamage || settings.TownRestoration) && _impactHost != null && _siteOfPlace != null && (steps > 0 || fresh.Count > 0 || _impactDirty))
        {
            _impactDirty = false;
            _impact.Step(_war, fresh, _impactHost, _siteOfPlace, _rel.GameIndex, settings.TownDamage, settings.TownRestoration, _supply.Running);
        }
        if (settings.TownTakeovers && _overrideHost != null && _siteOfPlace != null && (fresh.Count > 0 || _overrideUnloadDirty || (steerDue && _overrides.Pending.Count > 0)))
        {
            _overrideUnloadDirty = false;
            _overrides.Step(_war, fresh, _overrideHost, _siteOfPlace, log);
        }

        if (steps > 0 && settings.OutlawStrikes && _outlaws.Step(_war, _war.Now) is { } struck) log(struck);
        if (steps > 0) DustlifeView.Publish(DustlifeView.Capture(_war));
        StepPlans(world, _clanSet, fresh);
        Links(world.GameHours);
        _chronicle.Sync(_war);
        News(fresh);
        if (steps > 0 && settings.ComposerBeats) _composer.AskAgain(_war);
        Summary(world.GameHours);
        try { _recorder?.Step(_war); }
        catch (IOException e) { log($"record: stopped, the file could not be written ({e.Message})"); StopRecording(); }
    }

    Core.Recorder? _recorder;
    StreamWriter? _recordFile;
    string _recordPath = "";

    void StopRecording()
    {
        _recorder = null;
        try { _recordFile?.Dispose(); } catch (IOException) { }
        _recordFile = null;
    }

    /// <summary>
    /// For a long test run's map film: `dustlife record <name>` appends the war as data to
    /// <c>dustlife-records/&lt;name&gt;.jsonl</c> in Meitou's data folder (<see cref="Core.Recorder"/>); `dustlife record off` stops; alone it
    /// says where it writes. The name is letters, digits, '-' and '_' only, so it can't leave that folder. Not saved: after a load it is
    /// given again and the file goes on.
    /// </summary>
    string Record(string[] words)
    {
        string arg = words.Length > 1 ? words[1] : "";
        if (arg.Length == 0)
            return _recorder == null ? "not recording (dustlife record <name> | off)" : $"recording to {_recordPath}: {_recorder.Lines} lines, last day {_recorder.LastDay}";
        if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            bool was = _recorder != null;
            StopRecording();
            return was ? $"recording stopped: {_recordPath}" : "not recording";
        }

        if (_war is not { } w) return "no war yet";
        if (arg.Length > 64 || !arg.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return "the name may hold letters, digits, '-' and '_' only (at most 64)";
        string root = Environment.GetEnvironmentVariable("MEITOU_DATA_DIR") is { Length: > 0 } d ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou");
        try
        {
            StopRecording();
            string dir = Path.Combine(root, "dustlife-records");
            Directory.CreateDirectory(dir);
            _recordPath = Path.Combine(dir, arg + ".jsonl");
            _recordFile = new StreamWriter(new FileStream(_recordPath, FileMode.Append, FileAccess.Write, FileShare.Read));
            _recorder = new Core.Recorder(_recordFile);
            _recorder.Step(w);
            return $"recording to {_recordPath} (day {(int)(w.Now / 24)}; one line a game day and one per event)";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StopRecording();
            return $"could not open the record file: {e.Message}";
        }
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
        if (_costCalls > 0)
        {
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            log(FormattableString.Invariant($"day {day}: Dustlife's own work since the last day line: {_costTicks * ms / _costCalls:0.000} ms a call on average, worst {_costWorst * ms:0.0} ms, {_costCalls} calls, {_costTicks * ms / 1000:0.0} s in all; {_war?.Bands.Count ?? 0} bands, {_war?.Events.Count ?? 0} events kept"));
            (_costTicks, _costWorst, _costCalls) = (0, 0, 0);
        }
        if (settings.NewsOnScreen) log($"day {day}: war news on screen: {NewsShown} lines shown, {NewsHeldBack} held back (at most {NewsPerStep} a step); of {NewsRead} events read, {NewsTooFar} too small or too far, {NewsNoText} without a sentence");
        if (settings.MinorWars && _war != null)
            foreach (var t in Game.FeudState.TheatresOf(_war))
            {
                var m = _war.GetModule(t.Name) as Modules.Warfare;
                string held = string.Join(", ", t.Factions.Select(k => _war.FindFaction(k)).Where(f => f >= 0)
                    .Select(f => $"{_war.Factions[f].Name} {_war.Places.Count(p => p.Owner == f && t.Holds(p.Pos))}"));
                log($"day {day}: minor war {t.Name}: {(m == null ? "not running" : $"{m.Fired.Captures} places taken, {_war.Bands.Count(x => x.Alive && x.Owner == t.Name)} bands")}; places held: {held}");
            }
        if (settings.Raids && _war != null && Modules.Raids.Of(_war) is { } rd)
            log($"day {day}: raids: {rd.Sent} sent, {rd.Fights} fights decided, {rd.Arrived} bands arrived, {rd.Sacked} beat the defenders, {rd.Left} broke off, {rd.Freed} prisoners freed; not sent: {rd.NoTarget} no target in reach, {rd.StillOut} last raid still out, {rd.NearPlayer} too near you, {rd.NoRoom} no room; {_war.Bands.Count(x => x.Alive && x.Owner == rd.Name)} raid bands out now");
        if (settings.WarPlans || settings.SiegeSupply) log($"day {day}: {PlansSummary()}");
        if (settings.TownDamage || settings.TownRestoration) log($"day {day}: {_impact.Summary()}{(settings.TownRestoration && _supply.Running ? "; Supply Lines rebuilds the ruins, Dustlife only repairs towns" : "")}");
        if (settings.TownTakeovers) log($"day {day}: {_overrides.Summary()}");
        if (_campSites != null) log($"day {day}: {_campSites.Report()}");
        if (_blockade != null) log($"day {day}: {_blockade.Report()}");
        if (_live != null) log($"day {day}: {_live.Report()}");
        if (_occupation != null) log($"day {day}: {_occupation.Report()}");
        if (Modules.TownThreats.Of(_war!) is { } tw) log($"day {day}: {tw.Report()}; {_fief.Report()}");
        if (_rivalry != null) log($"day {day}: {_rivalry.Summary(hours)}");
        else if (settings.RivalryLimits) log($"day {day}: Rivalry Core: {(rivalry == null ? "not loaded" : "linked once real squads start")} (Dustlife's own squad cap only)");
        if (settings.WastelandNews)
            log($"day {day}: The Wasteland Remembers: {(_twr.Bound ? "linked" : "not found")}, {_twr.Sent} sent, {_twr.Refused} refused (repeats), {_twr.Capped} held back, {_twr.Failed} failed");
        if (settings.ComposerBeats)
            log($"day {day}: {_composer.Summary()}");
        if (settings.SupplyLinesEconomy)
            log($"day {day}: {_supply.Summary()}" + (Economy.Of(_war!) is { ExternalShort: > 0 } eco
                ? FormattableString.Invariant($"; {eco.ExternalShort} raises its towns could not pay in full ({eco.ExternalShortArms:0} arms, {eco.ExternalShortFood:0} food unpaid)") : ""));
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

            if (loaded) GameSource.ResolveTheatreHomes(_war, data);   // the save's owners are in place now: pick the real home seats

            if (Game.FeudState.Of(_war) is { } feuds)
                foreach (string note in feuds.Notes) log(note.StartsWith("rules ", StringComparison.Ordinal) ? note : "feuds from the game's data: " + note);
            if (loaded)
            {
                // a band whose war no longer runs (a setting turned off, or the feuds now read from the data under other names) has nobody
                // to think for it: it is taken off the map
                var names = _war.Modules.Select(m => m.Name).ToHashSet();
                int orphans = 0;
                foreach (var b in _war.Bands)
                    if (b.Alive && !b.External && b.Owner.Length > 0 && !names.Contains(b.Owner)) { _war.Disband(b); orphans++; }
                if (orphans > 0) log($"{orphans} bands of wars that no longer run in this world were taken off the map");
            }

            if (loaded && settings.MinorWars)
            {
                // the ground is set again at every load: a save from before the minor wars has none, and setting it twice changes nothing
                int ground = Game.FeudState.TheatresOf(_war).Sum(t => t.Apply(_war));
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

            _nestHolders.Clear();
            _townDirty = false;
            _impactDirty = true;
            _overrideUnloadDirty = false;
            _playerSampled = false;
            _watch.Prime(GameSource.Versions(data, _nestHolders));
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
            _campSites = null;                                  // the game drops camp furniture with the world; a new one starts clean
            _campHost = null;
            _blockade?.Clear();
            _blockade = null;
            _blockadeHost = null;
            _live = null;
            _liveHost = null;
            _occupation = null;
            _occupationHost = null;
            _toldNoTakeover = false;
            _fief.Reset();
            _fiefTowns.Clear();
            _fiefCounts.Clear();
            _lastFief = -1;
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
                    foreach (var t in Game.FeudState.TheatresOf(_war))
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

                if (settings.Raids)
                {
                    // a raid party near you is its faction's own roaming squad; a faction without a usable one raids off screen only
                    squadCfg.Wars.Add(Game.RaidRules.Name);
                    squadCfg.Raids.Add(Game.RaidRules.Name);
                    foreach (string key in (Modules.Raids.Of(_war)?.Cfg.Rules.Select(r => r.Faction) ?? []).Distinct())
                    {
                        if (!squadCfg.Templates.ContainsKey(key))
                        {
                            if (Game.RaidRules.Squads.TryGetValue(key, out string? squad) && GameSource.UsableSquad(data, squad)) squadCfg.Templates[key] = (squad, squad);
                            else if (GameSource.WarTemplates(data, key) is { } tpl) squadCfg.Templates[key] = tpl;
                        }
                        string name = _war.FindFaction(key) is >= 0 and var fi ? _war.Factions[fi].Name : key;
                        log(squadCfg.Templates.ContainsKey(key)
                            ? $"raids: {name}'s real squads: {squadCfg.Templates[key].Invader}"
                            : $"raids: {name} raids off screen only: it has no roaming squad to use for real squads near you");
                    }
                }

                foreach (var (key, squad) in DustlifeRules.Read().Squads)   // a mod's own choice comes first
                    if (GameSource.UsableSquad(data, squad)) squadCfg.Templates[key] = (squad, squad);
                    else log($"rules: the squad {squad} set for {key} is not usable (no such squad record, or it holds a unique character, slaves or prisoners)");

                _squads = new Squads(squadCfg) { Shared = limited ? shared : null };
                _host = new EngineSquads(world, population, _rel.GameIndex, _siteOfPlace);
                if (settings.SiegeCamps && settings.CampFurniture)
                {
                    _campSites = new CampSites();
                    _campHost = new EngineCamps(world, data, _rel.GameIndex);
                }

                if (settings.SiegeCamps && settings.Blockade && world.SystemsOf<Meitou.Simulation.Dialogue.DialogueSystem>() is [var talk, ..])
                {
                    _blockade = new Blockade();
                    _blockadeHost = new EngineBlockade(world, talk, () => _clanSet);
                }
                else if (settings.SiegeCamps && settings.Blockade) log("blockade: off, the game's dialogue system was not found");

                if (settings.SiegeCamps && settings.LiveAssaults) _live = new LiveSiege();
                if (_live != null || settings.FiefdomWar) _liveHost = new EngineLiveSiege(world, _rel.GameIndex, () => _clanSet);
                if (settings.OccupyingGuards)
                {
                    _occupation = new Occupation();
                    _occupationHost = new EngineOccupation(world, data, population, _host, _rel.GameIndex);
                }
                // the bands that march on a player's town are their faction's real squads near it, and camp outside it
                if (Modules.TownThreats.Of(_war) is { } townWar)
                {
                    squadCfg.Wars.Add(townWar.Name);
                    squadCfg.OwnTemplates[townWar.Name] = TownAttackers.Find(data, settings.ModdedFactions).ToDictionary(a => a.Key, a => a.Value.Squad);
                    squadCfg.OwnCampDistance[townWar.Name] = townWar.Cfg.SiegeOffset;
                }
                _squads.ClaimFound(_war, _host);
                if (_squads.OverShared > 0)
                    log($"War Orchestration: {_squads.OverShared} war bands from the save are over the squads all mods share: they stay, and no new one comes near you before there is room");
                var rel = _rel;
                if (settings.RivalryLimits && rivalry != null)
                    _rivalry = new RivalryLink(rivalry, f => f >= 0 && f < rel.GameIndex.Count ? rel.GameIndex[f] : -1, rel.HostileToPlayer);
            }
            if (loaded && _war.GetModule("warfare") is Modules.Warfare loadedWar && loadedWar.Cfg.FactionKeys.Count > 0)
            {
                // a faction that took a base mid-game before this save stays in the main war on reload
                foreach (var p in _war.Places)
                    if (p.Kind == PlaceKind.Base && !p.PlayerOwned && p.Owner >= 0 && p.Owner != p.OrigOwner && !_war.Factions[p.Owner].Fauna)
                    {
                        string key = _war.Factions[p.Owner].Key;
                        if (!loadedWar.Cfg.FactionKeys.Contains(key))
                        {
                            loadedWar.Cfg.FactionKeys.Add(key);
                            if (_squads != null && !_squads.Cfg.Templates.ContainsKey(key) && GameSource.WarTemplates(data, key) is { } tpl)
                                _squads.Cfg.Templates[key] = tpl;
                        }
                    }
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

    /// <summary>
    /// A real, non-player faction that held no placed town at startup just took one mid-game: add it to the war and relations at once
    /// (and to the main war + real squads when it takes a base), instead of leaving the town held by nobody until a reload.
    /// </summary>
    int RegisterMidGameFaction(string factionKey, Place place)
    {
        if (_war == null || _rel == null || factionKey == Meitou.Data.Gameplay.FactionData.PlayerId) return -1;
        int fi = _war.FindFaction(factionKey);
        if (fi < 0)
        {
            int gameIdx = data.FactionIndex(factionKey);
            if (gameIdx < 0 || gameIdx >= data.Factions.Count) return -1;
            var fd = data.Factions[gameIdx];
            if (fd.NotReal) return -1;
            fi = _war.AddFaction(fd.Id, fd.Name, fauna: false, slaver: GameSource.IsSlaver(fd));
            _rel.Add(data.Relations.IndexOf(fd.Id));
            log($"mid-game faction {fd.Name} took {place.Name} and is now in Dustlife's world");
        }

        if (place.Kind == PlaceKind.Base && _war.GetModule("warfare") is Modules.Warfare wf
            && wf.Cfg.FactionKeys.Count > 0 && !wf.Cfg.FactionKeys.Contains(factionKey))
        {
            wf.Cfg.FactionKeys.Add(factionKey);
            if (_squads != null && !_squads.Cfg.Templates.ContainsKey(factionKey) && GameSource.WarTemplates(data, factionKey) is { } tpl)
                _squads.Cfg.Templates[factionKey] = tpl;
            log($"mid-game faction {_war.Factions[fi].Name} joined the main war from {place.Name}");
        }

        return fi;
    }

    string? OccupationTemplate(string factionKey)
    {
        if (_squads == null) return null;
        if (_squads.Cfg.TemplateFor("warfare", factionKey, invader: false) is { } patrol) return patrol;
        if (_squads.Cfg.TemplateFor("warfare", factionKey, invader: true) is { } inv) return inv;
        if (GameSource.WarTemplates(data, factionKey) is { } found)
        {
            _squads.Cfg.Templates[factionKey] = found;
            return found.Patrol;
        }

        return null;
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
        if (_war == null || _war.Events.Count == 0 || _war.Events[^1].Seq <= _newsSeq) return [];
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

    /// <summary>
    /// The player's Fiefdom towns as places of the war (Dustlife's map is the game's placed towns: a player's outpost was never in it). A
    /// town Fiefdom lists is added once, held by nobody and marked the player's, so no rule of the war but
    /// <see cref="Modules.TownThreats"/> touches it; one it no longer lists goes quiet. Without Fiefdom nothing is added.
    /// </summary>
    void FiefdomSync(Meitou.Simulation.World world)
    {
        if (!settings.FiefdomWar || _war is not { } w || Modules.TownThreats.Of(w) is not { } threats) return;
        if (_lastFief >= 0 && world.Tick - _lastFief is >= 0 and < FiefTicks) return;
        _lastFief = world.Tick;
        bool was = _fief.Bound;
        if (!_fief.Bind()) return;
        if (!was) log("Fiefdom found: the war reaches your Fiefdom towns (a warning first, nothing decided while your people are away)");
        threats.Read ??= id => _fiefCounts.GetValueOrDefault(id);
        var towns = _fief.Towns(world);
        if (!_fief.Bound) { log($"Fiefdom: the link is off for this world ({_fief.Failed})"); return; }
        _fiefTowns.Clear();
        foreach (var t in towns)
        {
            string key = threats.Cfg.KeyPrefix + t.Key;
            int id = w.FindPlace(key);
            if (id < 0)
            {
                id = w.AddPlace(key, t.Name, t.Centre, PlaceKind.Base, 0, -1, playerOwned: true, real: false);
                log($"your town {t.Name} is in the war's map now (place {id})");
            }

            var p = w.Places[id];
            (p.Name, p.Pos, p.Active) = (t.Name, t.Centre, true);
            _fiefTowns[id] = t;
            _fiefCounts[id] = _fief.Count(world, t.Key);
        }

        foreach (var p in w.Places)
            if (p.PlayerOwned && p.Key.StartsWith(threats.Cfg.KeyPrefix, StringComparison.Ordinal) && !_fiefTowns.ContainsKey(p.Id)) p.Active = false;
    }

    /// <summary>Tells what <see cref="Modules.TownThreats"/> did at this step, on screen and in the town's own news, and takes the stores it says go.</summary>
    void ThreatNotices(Meitou.Simulation.World world)
    {
        if (_war is not { } w || Modules.TownThreats.Of(w) is not { } threats) return;
        foreach (var n in threats.Drain())
        {
            if (w.PlaceById(n.Place) is not { } p || n.Faction < 0 || n.Faction >= w.Factions.Count) continue;
            string who = w.Factions[n.Faction].Name, from = w.PlaceById(n.From)?.Name ?? "";
            string time = n.Hours >= 23 ? DustlifeText.Days(n.Hours / 24) : DustlifeText.Hours(Math.Max(1, n.Hours));
            string text = n.Kind switch
            {
                Modules.ThreatNote.Warned => ModText.Format("War orders: {1} will march from {2} on your town {3} in about {4}. They come for {5}.", who, from, p.Name, time,
                    ModText.Get("its stores")),
                Modules.ThreatNote.Marching => ModText.Format("{1} have marched on your town {2}.", who, p.Name),
                Modules.ThreatNote.Arrived => ModText.Format("{1} are camped outside your town {2}. They attack when your people are there, and wait about {3} if they are not.", who, p.Name, time),
                Modules.ThreatNote.Waiting => ModText.Format("{1} still besiege your town {2}. If nobody comes, they leave in about {3} with some of its stores.", who, p.Name, time),
                Modules.ThreatNote.CalledOff => ModText.Format("{1} have called off their attack on your town {2}.", who, p.Name),
                Modules.ThreatNote.DrivenOff => ModText.Format("{1} were driven off from your town {2}.", who, p.Name),
                Modules.ThreatNote.GaveUp => ModText.Format("{1} gave up the siege of your town {2} and went home.", who, p.Name),
                Modules.ThreatNote.CouldNotBreakIn => ModText.Format("{1} could not break into your town {2} and went home.", who, p.Name),
                Modules.ThreatNote.Sacked => ModText.Format("{1} have beaten the defenders of your town {2} and are sacking it.", who, p.Name),
                _ => ModText.Format("{1} have left your town {2}.", who, p.Name),
            };
            if (n.Share > 0 && _fiefTowns.TryGetValue(n.Place, out var town) && _fief.CarryOff(world, town.Key, n.Share) is > 0 and var units)
                text += " " + ModText.Format("They carried off {1} units from its stores.", Core.World.Num(units));
            Notice(world, text);
            if (_fiefTowns.TryGetValue(n.Place, out var at)) _fief.PostNews(world, at.Key, text);
        }
    }

    void Notice(Meitou.Simulation.World world, string text)
    {
        log(text);
        if (settings.NewsOnScreen) world.PostAll(text);
    }

    /// <summary>
    /// What the war's own news leaves out, for a player who goes to look (user, 2026-12-29: a siege in the news, nobody there, then the
    /// town "fell"): where the besiegers of a siege near the player's people are camped and that they wait, and, once in a world, that a
    /// town which changed hands stays as it was in the game while "Off-screen town takeovers" is off.
    /// </summary>
    void SiegeNotices(Meitou.Simulation.World world, List<WorldEvent> fresh)
    {
        if (_war is not { } w) return;
        foreach (var e in fresh)
        {
            if (w.PlaceById(e.Place) is not { } place) continue;
            if (e.Key == "siege_begin" && w.PlayerPos.Count > 0 && w.NearestPlayerDist(e.Pos) <= NewsNear
                && w.Bands.FirstOrDefault(b => b.Alive && b.State == BandState.Siege && b.Target == place.Id && b.Faction == e.A) is { } band
                && w.PlaceById(band.Home) is { } home && home.Id != place.Id)
                Notice(world, ModText.Format("The besiegers of {1} are camped outside it, on the side toward {2}. They wait for hunger before they go in.", place.Name, home.Name));
            else if (e.Type == EventType.Capture && place.Kind == PlaceKind.Base && !settings.TownTakeovers && !_toldNoTakeover)
            {
                _toldNoTakeover = true;
                Notice(world, ModText.Format("{1} has changed hands in the war, but the town you see stays as it was. To have towns really change hands, turn on \"Off-screen town takeovers\" in Dustlife's settings.", place.Name));
            }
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
        foreach (var wf in _war.Modules.OfType<Modules.Warfare>())
            foreach (var s in wf.Ps)
            {
                hasher.Add(s.PlanTarget);
                hasher.Add(s.PlanKnown ? 1 : 0);
                hasher.Add(s.Column);
                hasher.Add(BitConverter.DoubleToInt64Bits(s.Endurance));
            }
        if (SwampState.Of(_war) is { } swamp)
        {
            hasher.Add(swamp.Hot ? 1 : 0);
            hasher.Add(BitConverter.DoubleToInt64Bits(swamp.Since));
        }
        if (Modules.Raids.Of(_war) is { } raids)
        {
            hasher.Add(raids.Next.Count);
            foreach (var (k, v) in raids.Next.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                hasher.Add(k.Length);
                foreach (char c in k) hasher.Add(c);
                hasher.Add(BitConverter.DoubleToInt64Bits(v));
            }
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

    [Setting("Siege camps put up tents and fences", Hint = "With \"Siege camps near you\" on: a siege camp is more than its soldiers. A fence with its opening toward the town, tents, a campfire with camp beds, barrels and torches stand there while the besiegers do; from the second war band on it is a bigger camp with a command tent, short walls and mounted crossbows. It goes when the siege ends (a test: off by default).")]
    public bool CampFurniture { get; set; }

    [Setting("Besiegers stop and search", Hint = "With \"Siege camps near you\" on: a siege camp that is not your enemy stops your people when they come near carrying food. Its leader walks up and demands it. Hand it over and you pass; refuse, or stand there too long, and that camp attacks you (the camp only, for a few hours: your standing with its faction is left alone). Walk away and nothing happens (a test: off by default).")]
    public bool Blockade { get; set; }

    [Setting("Live assaults near you", Hint = "With \"Siege camps near you\" on: when a town near your people is ready to fall, it does not simply change hands. The besiegers' squads go in, and the fight you can see and join decides: the town falls when the attackers still standing in it outnumber its defenders two to one, and the siege breaks when the attackers are beaten. After 12 game hours with no winner the war's own rule decides again.")]
    public bool LiveAssaults { get; set; } = true;

    [Setting("The war reaches your Fiefdom towns", Hint = "With the mod Fiefdom: a town you made on one of your outposts is part of the war after its first 10 days. Only a faction that is already your enemy, with a base in reach and something to gain, attacks it, and you are warned at least 2 days ahead, also in the town's own news. The attackers camp outside. With your people there the fight you see decides: beat them and they are gone; lose and the town is sacked for some hours. While you are away nothing is decided: they wait up to 5 days, then leave with a small share of the town stock. Boxes you keep for yourself are never touched, and the town is never taken. Needs \"Real squads near you\" and \"Siege camps near you\".")]
    public bool FiefdomWar { get; set; } = true;

    [Setting("Siege damage and ruins", Hint = "Sieges and town falls damage and ruin buildings in the real world (never player-owned buildings).")]
    public bool TownDamage { get; set; } = true;

    [Setting("Peacetime town restoration", Hint = "Factions holding a town peacefully gradually repair war damage and stand ruins back up. With PZA's Supply Lines running, it rebuilds mines, farms and ruins from delivered materials instead, and Dustlife only repairs towns.")]
    public bool TownRestoration { get; set; } = true;

    [Setting("Off-screen town takeovers", Hint = "When Dustlife conquers a town off screen, switch it to a matching faction override and rehome its defeated garrison. This changes the town in your save for good (off by default).")]
    public bool TownTakeovers { get; set; }

    [Setting("Occupying guards in taken towns", Hint = "When a faction conquers a town that has no override for it (or while off-screen town takeovers are off), the old owner's guards are held back and the winner posts real occupying squads there while you are near. If the old owner retakes the town, its own guards return.")]
    public bool OccupyingGuards { get; set; } = true;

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

    [Setting("Minor faction raids", Hint = "Minor factions raid a bigger enemy's places near their own and go home again: the Flotsam Ninjas at the Holy Nation around Rebirth, the Berserkers and the Band of Bones at the Shek. A raid never takes a place (a test: off by default).")]
    public bool Raids { get; set; }

    [Setting("Feuds from the game's data", Hint = "With minor faction wars or raids on: who feuds and who raids is read from the loaded game data, not from Dustlife's own list, so factions and towns added by other mods take part. Only factions the records name as enemies, with places in each other's reach (a test: off by default).")]
    public bool DataFeuds { get; set; }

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
