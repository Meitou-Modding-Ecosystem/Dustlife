// Dustlife (A-Life for Kenshi) for Meitou: the `dustlife` console command (status, on|off, reset, reload, war, bands, siege). Author:
// PZA. Licence: GPLv3 or later.
using System.Globalization;
using System.Numerics;
using System.Text;
using Dustlife.Core;
using Dustlife.Game;
using Meitou.Simulation;

namespace Dustlife;

public sealed partial class DustlifeSystem
{
    public static readonly string[] AdminSubcommands = ["on", "off", "reset", "reload", "war", "bands", "siege", "town", "plans", "squads", "besiege", "starve", "feud", "raid", "record"];

    public const string AdminUsage = "dustlife help|status|war|bands|siege <town>|town <town>|plans|squads|besiege <town>|starve <town>|feud <place>|raid <place>|record [<name>|off]|on|off|reset [--yes]|reload";

    public const string AdminHelp = """
        Dustlife admin commands (help and status: anyone; the rest: single player, the server, or a player on the server's pza-admins.txt)
          dustlife status          version, on or off, the war in one line
          dustlife war             the factions, the places they hold and their war bands
          dustlife bands           the war bands by what they are doing, and the nearest to the players
          dustlife siege <town>    who holds a town and who besieges it
          dustlife besiege <town>  for tests: the nearest hostile war band besieges the town at once
          dustlife starve <town>   for tests: a besieged town's stores run out, so it is ready to fall within the hour
          dustlife feud <place>    for tests: a minor war's nearest hostile crew marches on the place at once, from at most 9 km
          dustlife raid <place>    for tests: a raiding faction hostile to the place's holder raids it at once, from at most 9 km
          dustlife record <name>   for long test runs: writes the war as data, a line a game day, to dustlife-records/<name>.jsonl in Meitou's data folder (off: stop)
          dustlife squads          the war bands that are real squads now: each member's order, and who is fighting
          dustlife town <town>     war wear, pending ruins/restorations and override state of a town
          dustlife plans [give]    the attacks being planned (give: puts stolen war orders in your bag, for tests)
          dustlife on | off        run or stop the war in this world (saved with the world)
          dustlife reset [--yes]   start a new war in this world (without --yes: says what it would clear)
          dustlife reload          nothing to re-read: the settings are live and Dustlife reads no data files of its own
        README: "Admin commands".
        """;

    static readonly WeakReference<DustlifeSystem?> LocalSystem = new(null);
    static long s_localTick = long.MinValue / 2;

    /// <summary>The status line, from this machine's own world; a joined player's says what the server sent for the World Map.</summary>
    public static string LocalStatus(string version, long tick, IReadOnlyList<object> extras) =>
        LocalSystem.TryGetTarget(out var system) && system != null && Math.Abs(tick - s_localTick) < 600
            ? $"Dustlife {version}: {system.Status()}"
            : DustlifeView.In(extras) is { } v
                ? $"Dustlife {version}: runs on the server; your World Map shows day {(int)(v.Hours / 24)}: {v.Sieges.Count} towns besieged, "
                  + $"{v.Marching.Count} bands marching, {v.Flipped.Count} places taken, {v.Plans.Count} planned attacks known"
                : $"Dustlife {version}: runs on the server; no war on your World Map yet";

    public void Inputs(Meitou.Simulation.World world, IReadOnlyList<SimCommand> commands)
    {
        LocalSystem.SetTarget(this);
        s_localTick = world.Tick;
        for (int i = 0; i < commands.Count; i++)
            if (commands[i] is PzaAdminCommand c) PzaAdmin.Handle(world, c, log, words => Admin(words));
    }

    internal string Status()
    {
        string on = admin?.Off == true ? "off (dustlife off, saved with the world)" : !settings.Enabled ? "off (the Dustlife war setting)" : "on";
        if (_war is not { } w) return $"{on}; no war yet";
        int alive = w.Bands.Count(b => b.Alive), marching = w.Bands.Count(b => b.Alive && b.State == BandState.Moving);
        return $"{on}; day {(int)(w.Now / 24)}: {w.Places.Count} places, {w.Factions.Count} factions, {alive} war bands ({marching} marching), " +
               $"{w.BesiegedPlaces().Count} towns besieged, {_squads?.SquadOf.Count ?? 0} squads in the game; " +
               $"war news on screen {(settings.NewsOnScreen ? "on" : "off")}: {NewsShown} shown of {NewsRead} read ({NewsTooFar} too small or too far, {NewsNoText} without a sentence), " +
               $"read up to event {NewsSeq} of {(w.Events.Count == 0 ? 0 : w.Events[^1].Seq)}";
    }

    internal string Admin(string[] words)
    {
        string sub = words[0].ToLowerInvariant();
        switch (sub)
        {
            case "on":
            case "off":
                if (admin == null) return "no switch in this world";
                admin.Off = sub == "off";
                if (admin.Off) DustlifeView.Publish(null);   // the map must not show a war that stands still
                return admin.Off ? "the war stops in this world (saved with the world)" : "the war runs again";
            case "reload":
                return "nothing to re-read: the settings are live and Dustlife reads no data files of its own";
            case "reset":
                return Reset(words.Contains("--yes"));
            case "record":
                return Record(words);
        }
        if (_war is not { } w) return "no war yet";
        return sub switch
        {
            "war" => Overview(w),
            "bands" => Bands(w),
            "siege" => Siege(w, string.Join(' ', words.Skip(1))),
            "plans" => PlansCommand(w, words),
            "squads" => SquadsInGame(),
            "besiege" => Besiege(w, string.Join(' ', words.Skip(1))),
            "starve" => Starve(w, string.Join(' ', words.Skip(1))),
            "feud" => Feud(w, string.Join(' ', words.Skip(1))),
            "raid" => _rel == null ? "no war" : RaidOn(w, _rel, string.Join(' ', words.Skip(1))),
            "town" => TownState(w, string.Join(' ', words.Skip(1))),
            _ => "no such subcommand",
        };
    }

    string SquadsInGame()
    {
        if (_squads is not { SquadOf.Count: > 0 } live || _host is not Game.EngineSquads host || _war is not { } w)
            return "no war bands are real squads now" + Shared("; ") + (_squads == null ? "" : "; " + _squads.Summary(_host?.LastRefusal));
        return string.Join("\n", live.SquadOf.Select(s => $"band {s.Key} ({Named(w, w.FindBand(s.Key)?.Faction ?? -1)}, " +
            $"{w.FindBand(s.Key)?.State.ToString().ToLowerInvariant() ?? "gone"}{CampText(w, live, s.Key)}): {(host.Loaded(s.Value) ? host.Describe(s.Value) : "out of sight")}")) +
            $"\ncamps: {live.Camps.Count} now, {live.CampGathered} legs back to camp, {live.CampAssaults} sent in" + Shared("\n");
    }

    /// <summary>For tests: the nearest war band hostile to a town's holder is put at its siege line at once, as if it had just arrived.</summary>
    string Besiege(Core.World w, string town)
    {
        if (WarModule is not { } war || _rel == null) return "no war module";
        var place = w.Places.Find(p => p.Name.Equals(town, StringComparison.OrdinalIgnoreCase));
        if (place == null || place.Owner < 0) return $"no held town named '{town}'";
        var band = w.Bands.Where(b => b.Alive && !b.External && b.Owner == "warfare" && b.Role != BandRole.Traveller && b.State != BandState.Siege
                                      && w.Hostile(b.Faction, place.Owner, _rel))
            .OrderBy(b => Vector2.DistanceSquared(b.Pos, place.Pos)).FirstOrDefault();
        if (band == null)
            return $"no free war band is hostile to {Named(w, place.Owner)} ({w.Bands.Count(b => b.Alive && b.Owner == "warfare")} warfare bands, " +
                   $"{w.Bands.Count(b => b.Alive && w.Hostile(b.Faction, place.Owner, _rel))} hostile bands of any owner)";
        band.Role = BandRole.Invader;
        band.Target = place.Id;
        band.TargetPos = place.Pos;
        float d = Vector2.Distance(band.Pos, place.Pos);
        band.Pos = d > 1 ? place.Pos + (band.Pos - place.Pos) / d * 2000 : place.Pos + new Vector2(2000, 0);
        long before = w.Events.Count == 0 ? 0 : w.Events[^1].Seq;
        war.OnArrive(w, band, _rel);
        var last = w.Events.Count == 0 ? null : w.Events[^1];
        string news = last != null && last.Seq > before
            ? $"its news is event {last.Seq} ({last.Key}, importance {last.Importance}); the screen has read up to {NewsSeq}"
            : $"no news event came of it (the last is {before}; the screen has read up to {NewsSeq})";
        return $"{Named(w, band.Faction)} band {band.Id} ({band.Size}) besieges {place.Name} now (a test command); {news}";
    }

    /// <summary>
    /// For tests: the nearest free crew of a minor war that is hostile to a place's holder marches on it at once (one is raised at its
    /// faction's nearest seat when none is free), starting at most 9 km out. The answer gives where it is, so a test can stand near its road.
    /// </summary>
    string Feud(Core.World w, string name) => _rel == null ? "no war" : FeudOn(w, _rel, name);

    internal static string FeudOn(Core.World w, IRelations rel, string name)
    {
        var theatres = Game.FeudState.TheatresOf(w).Where(t => w.GetModule(t.Name) != null).ToList();
        if (theatres.Count == 0) return "no minor war is running (setting \"Minor faction wars\" is off)";
        var place = w.Places.Where(p => p.Owner >= 0 && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && theatres.Any(t => t.Holds(p.Pos))).FirstOrDefault();
        if (place == null) return $"no held place named '{name}' inside a minor war's circle";
        var t = theatres.First(x => x.Holds(place.Pos));
        if (!t.Factions.Contains(w.Factions[place.Owner].Key)) return $"{place.Name} is held by {Named(w, place.Owner)}, who is not in {t.Name}";
        var band = w.Bands.Where(b => b.Alive && !b.External && b.Owner == t.Name && b.State != BandState.Siege && w.Hostile(b.Faction, place.Owner, rel))
            .OrderBy(b => Vector2.DistanceSquared(b.Pos, place.Pos)).FirstOrDefault();
        string how = "the nearest free crew";
        if (band == null)
        {
            var seat = w.Places.Where(p => p.Owner >= 0 && p.Id != place.Id && t.Holds(p.Pos) && t.Factions.Contains(w.Factions[p.Owner].Key) && w.Hostile(p.Owner, place.Owner, rel))
                .OrderBy(p => Vector2.DistanceSquared(p.Pos, place.Pos)).FirstOrDefault();
            if (seat == null) return $"nobody in {t.Name} is hostile to {Named(w, place.Owner)} in the game's relations";
            band = w.FindBand(w.SpawnBand(seat.Owner, seat.Id, BandRole.Invader, seat.Pos, t.Name));
            if (band == null) return $"no crew could be raised at {seat.Name}";
            how = $"a crew raised at {seat.Name}";
        }

        float d = Vector2.Distance(band.Pos, place.Pos);
        if (d > 9000) band.Pos = place.Pos + (band.Pos - place.Pos) / d * 9000;
        w.Send(band, place.Id, BandRole.Invader);
        return string.Create(CultureInfo.InvariantCulture,
            $"{Named(w, band.Faction)} band {band.Id} ({band.Size}), {how}, marches on {place.Name} now from ({band.Pos.X:0}, {band.Pos.Y:0}), {Vector2.Distance(band.Pos, place.Pos):0} away; {place.Name} is at ({place.Pos.X:0}, {place.Pos.Y:0}) (a test command)");
    }

    /// <summary>For tests: a raid on a place at once (setting "Minor faction raids"), starting at most 9 km out.</summary>
    internal static string RaidOn(Core.World w, IRelations rel, string name)
    {
        if (Modules.Raids.Of(w) is not { } raids) return "no raids are running (setting \"Minor faction raids\" is off)";
        var places = w.Places.Where(p => p.Owner >= 0 && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (places.Count == 0) return $"no held place named '{name}'";
        foreach (var place in places)
            if (raids.Force(w, place, rel, 9000) is { } said) return said + " (a test command)";
        return $"no raiding faction is hostile to {Named(w, places[0].Owner)}, the holder of {places[0].Name}, or none could be raised";
    }

    /// <summary>For tests: a besieged town's siege clock is cut short, so the real "starving" and "ready to fall" steps come at once.</summary>
    string Starve(Core.World w, string town)
    {
        if (WarModule is not { } war) return "no war module";
        var place = w.Places.Find(p => p.Name.Equals(town, StringComparison.OrdinalIgnoreCase));
        if (place == null || place.Id >= war.Ps.Count) return $"no town named '{town}'";
        var s = war.Ps[place.Id];
        if (s.Invested < 0) return $"{place.Name} is not besieged (or its siege clock has not started: wait a moment)";
        s.Endurance = Math.Min(s.Endurance, (float)(w.Now - s.Invested) + 0.5f);
        return $"{place.Name}'s stores run out: ready to fall within the hour (a test command); it was in phase {s.Phase}";
    }

    /// <summary>For a siege camp: where it stands and how far from its town.</summary>
    static string CampText(Core.World w, Game.Squads live, int band) =>
        live.Camps.Contains(band) && w.FindBand(band) is { } b && w.PlaceById(b.Target) is { } at
            ? FormattableString.Invariant($", siege camp at {b.Pos.X:0} {b.Pos.Y:0}, {System.Numerics.Vector2.Distance(b.Pos, at.Pos):0} from {at.Name}")
            : "";

    /// <summary>Dustlife's part of War Orchestration's shared limit, after <paramref name="before"/>; "" without it.</summary>
    string Shared(string before) => _squads is { Shared: not null } s ? before + "War Orchestration: " + s.SharedText() : "";

    string Reset(bool yes)
    {
        if (_war is not { } w) return "nothing to clear: no war yet";
        int squads = _squads?.SquadOf.Count ?? 0;
        if (!yes) return $"would clear this world's war ({w.Bands.Count(b => b.Alive)} bands, {w.Places.Count} places' holders, its news) and start a new one; " +
                         $"{squads} squads are in the game. Say `dustlife reset --yes`";
        int back = 0;
        if (_squads != null && _host != null)
            foreach (int squad in _squads.SquadOf.Values.ToList())
                if (_host.GiveBack(squad)) back++;
        NewWorld(shared);
        _war = null;
        _rel = null;
        if (_campSites != null && _campHost != null) _campSites.FoldAll(_campHost);
        _campSites = null;
        _campHost = null;
        _blockade?.Clear();
        _blockade = null;
        _blockadeHost = null;
        _live = null;
        _liveHost = null;
        _squads = null;
        _host = null;
        _rivalry = null;
        _pendingSave = null;
        _failed = false;
        _twr = new WastelandLink();
        _outlaws = new OutlawLink();
        _composer = new ComposerLink();
        _impact = new TownImpact();
        _overrides = new TownOverrides();
        _impactHost = null;
        _overrideHost = null;
        _siteOfPlace = null;
        _placeOfSite = null;
        return $"the war is cleared; a new one starts at once ({back} of {squads} squads taken back, the rest stay ordinary squads)";
    }

    static string Named(Core.World w, int faction) => faction >= 0 && faction < w.Factions.Count ? w.Factions[faction].Name : "nobody";

    static string Overview(Core.World w)
    {
        var rows = w.Factions.Select((f, i) => (f, i, places: w.Places.Count(p => p.Owner == i), bands: w.Bands.Count(b => b.Alive && b.Faction == i)))
            .Where(r => !r.f.Fauna && r.places > 0).OrderByDescending(r => r.places).ThenByDescending(r => r.bands).ToList();
        var top = string.Join("; ", rows.Take(10).Select(r => $"{r.f.Name}: {r.places} places, {r.bands} bands"));
        return rows.Count > 10 ? $"{top}; and {rows.Count - 10} more factions" : top;
    }

    static string Bands(Core.World w)
    {
        var alive = w.Bands.Where(b => b.Alive).ToList();
        string states = string.Join(", ", alive.GroupBy(b => b.State).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}"));
        if (w.PlayerPos.Count == 0) return $"{alive.Count} bands: {states}";
        var near = alive.Select(b => (b, d: w.NearestPlayerDist(b.Pos))).OrderBy(r => r.d).Take(5)
            .Select(r => $"{Named(w, r.b.Faction)} {r.b.Role.ToString().ToLowerInvariant()} of {r.b.Size}, {r.b.State.ToString().ToLowerInvariant()}, {r.d:0} away");
        return $"{alive.Count} bands: {states}; nearest the players: {string.Join("; ", near)}";
    }

    static string Siege(Core.World w, string town)
    {
        if (town.Length == 0)
        {
            var all = w.BesiegedPlaces().Select(w.PlaceById).OfType<Place>().Select(p => p.Name).Order().ToList();
            return all.Count == 0 ? "no town is besieged" : $"besieged: {string.Join(", ", all)} (dustlife siege <town> for one)";
        }
        var place = w.Places.Find(p => p.Name.Equals(town, StringComparison.OrdinalIgnoreCase))
                    ?? w.Places.Find(p => p.Name.Contains(town, StringComparison.OrdinalIgnoreCase));
        if (place == null) return $"no town named '{town}'";
        var besiegers = w.Bands.Where(b => b.Alive && b.State == BandState.Siege && b.Target == place.Id)
            .Select(b => $"{Named(w, b.Faction)} ({b.Size})").ToList();
        return $"{place.Name}, held by {Named(w, place.Owner)}: {(besiegers.Count == 0 ? "not besieged" : "besieged by " + string.Join(", ", besiegers) + SiegeTime(w, place.Id))}";
    }

    static string SiegeTime(Core.World w, int place) => (w.GetModule("warfare") as Modules.Warfare)?.SiegeLeft(w, place) is not { } t ? ""
        : FormattableString.Invariant($"; it holds out {t.Holds / 24:0.0} more days, they stay {t.Stay / 24:0.0} more");

    string TownState(Core.World w, string town)
    {
        if (town.Length == 0)
            return $"{_impact.Summary()}; {_overrides.Summary()}";
        var place = w.Places.Find(p => p.Name.Equals(town, StringComparison.OrdinalIgnoreCase))
                    ?? w.Places.Find(p => p.Name.Contains(town, StringComparison.OrdinalIgnoreCase));
        if (place == null) return $"no town named '{town}'";
        string wear = _impact.Wear.TryGetValue(place.Key, out var pw)
            ? $"wear {pw.SiegeDamage:0.00}, pending ruins {pw.PendingRuins}, pending restores {pw.PendingRestores}, peace {pw.PeaceHours:0.0}h"
            : "pristine";
        string over = _overrides.Pending.TryGetValue(place.Key, out var pend)
            ? $"override pending ({(pend.Length == 0 ? "original" : pend)})"
            : _overrides.Held.Contains(place.Key) ? "override held" : "no override";
        return $"{place.Name} ({Named(w, place.Owner)}): {wear}; {over}";
    }
}
