// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
//
// The balance runner (port step 3): the reference's balance.cpp in C#. It builds the world from a map file the way the reference did
// (same place kinds, resource points, caps, locked places, modules, speed), runs it hour by hour with no player near anything, and
// reports what the reference's runs recorded, so the two can be compared on the same seeds.
//   Usage: dotnet run -- --map <map.tsv> [--days 90] [--seed 1] [--runs 1] [--scenario stack|ease] [--tag NAME] [--out runs.csv] [--motives]
//          [--snapshots <file>]  (the first run's map, one JSON line a day: tools/make_cover.py draws the Workshop cover from it)
//          [--edges <edges.tsv>] [--cutroads] [--hub] [--plans] [--supply] [--story <file>]  (the first run's war story, and story metrics for all)
// The map file (F / H / P / N lines: factions, hostile pairs, factions hostile to the player, places) is made from the game's data and
// stays outside the repo.
using System.Globalization;
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;

const string kHn = Lore.HolyNation, kUc = Lore.UnitedCities, kShek = Lore.Shek, kSt = Lore.SlaveTraders, kTg = Lore.TradersGuild;
var bastCenter = Lore.BastCenter;
const float bastRadius = Lore.BastRadius, ucWeakBelow = Lore.UcWeakBelow;

string mapPath = "", scenario = "", tag = "", outCsv = "dustlife_balance_runs.csv";
int days = 90, runs = 1;
float reference = 0, swamp = 0, minor = 0;
bool raidsOn = false, noFeeders = false;
int swampFrom = 0;
bool motives = false, cutRoads = false, hub = false, plans = false, supply = false;
string storyPath = "", snapPath = "";
string edgesPath = "";
ulong seed = 1;
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} needs a value");
    switch (a)
    {
        case "--map": mapPath = Next(); break;
        case "--days": days = Math.Clamp(int.Parse(Next(), CultureInfo.InvariantCulture), 1, 3650); break;
        case "--seed": seed = ulong.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--runs": runs = Math.Clamp(int.Parse(Next(), CultureInfo.InvariantCulture), 1, 1000); break;
        case "--scenario": scenario = Next(); if (scenario is not ("stack" or "ease")) throw new ArgumentException("scenario: stack or ease"); break;
        case "--tag": tag = Next(); break;
        case "--out": outCsv = Next(); break;
        case "--motives": motives = true; break;
        case "--edges": edgesPath = Next(); break;
        case "--cutroads": cutRoads = true; break;
        case "--hub": hub = true; break;
        case "--swamp": swamp = float.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--minor": minor = float.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--swamp-from": swampFrom = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--reference": reference = float.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--plans": plans = true; break;
        case "--raids": raidsOn = true; break;
        case "--no-feeders": noFeeders = true; break;
        case "--supply": supply = true; break;
        case "--story": storyPath = Next(); break;
        case "--snapshots": snapPath = Next(); break;
        default: throw new ArgumentException($"unknown argument {a}");
    }
}

var map = MapFile.Read(mapPath);
if (cutRoads && edgesPath.Length == 0) throw new ArgumentException("--cutroads needs --edges");
var results = new List<RunResult>();
(int Matched, int Missed) roadsMatched = (0, 0);
ulong firstSeed = seed;
for (int k = 0; k < runs; k++) results.Add(Run(seed + (ulong)k));

bool fresh = !File.Exists(outCsv);
using (var csv = new StreamWriter(outCsv, append: true))
{
    if (fresh) csv.WriteLine("tag,scenario,seed,days,ucBast30,ucBast60,ucBast90,bastTotal,hnBastTook,ucBastTook,bastLastDay,osPowLate,ucOsTook,stackFell,falsifiers,hnNoBase,skNoBase,ms");
    foreach (var r in results)
        csv.WriteLine(string.Join(",", tag, scenario.Length == 0 ? "control" : scenario, r.Seed, days, r.UcBast[0], r.UcBast[1], r.UcBast[2], r.BastTotal,
            r.HnBastTook, r.UcBastTook, r.BastLastDay, r.OsPowLate.ToString("0.0", CultureInfo.InvariantCulture), r.UcOsTook, r.StackFell, r.Falsifiers,
            r.NoBaseDay[0], r.NoBaseDay[2], r.Ms));
}

double Mean(Func<RunResult, double> f) => results.Average(f);
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"{tag} / {(scenario.Length == 0 ? "control" : scenario)} / {days} days: {runs} runs, {Mean(r => r.Ms):0} ms a run"));
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  Bast front: UC holds {Mean(r => r.UcBast[0]):0.0} / {Mean(r => r.UcBast[1]):0.0} / {Mean(r => r.UcBast[2]):0.0} of {results[0].BastTotal} (days 30/60/90) | Holy Nation took {Mean(r => r.HnBastTook):0.0}, UC took {Mean(r => r.UcBastTook):0.0} per run"));
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  front still moving after day 60 in {results.Count(r => r.BastLastDay > 60)} of {runs} runs"));
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  Okran's Shield: Holy Nation power (last 30 days) {Mean(r => r.OsPowLate):0} | UC took it in {results.Count(r => r.UcOsTook > 0)} runs | Stack fell in {results.Count(r => r.StackFell > 0)} runs"));
if (plans || supply)
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  plans a run: {Mean(r => r.War.PlansMade):0.0} made, {Mean(r => r.War.PlansMarched):0.0} marched, {Mean(r => r.War.PlansCalledOff):0.0} called off | columns: {Mean(r => r.War.ColumnsSent):0.0} sent, {Mean(r => r.War.ColumnsIn):0.0} in, {Mean(r => r.War.ColumnsLost):0.0} lost, {Mean(r => r.War.ColumnsNoFood):0.0} no food, {Mean(r => r.War.ColumnsNoSource):0.0} no source"));
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  FIXES main war: captures days 1-30 {Mean(r => r.Fix[0]):0.0}, after {Mean(r => r.Fix[1]):0.0} (towns {Mean(r => r.Fix[2]):0.0}) | marches {Mean(r => r.Fix[3]):0.0} / {Mean(r => r.Fix[4]):0.0} | bands at the end {Mean(r => r.Fix[5]):0} ({Mean(r => r.Fix[6]):0} garrison, {Mean(r => r.Fix[5] - r.Fix[6]):0} in the field) | ready to fall {Mean(r => r.Fix[7]):0.0}, overrun {Mean(r => r.Fix[8]):0.0} | raids refused for room {Mean(r => r.Fix[9]):0.0} | places not with their first holder at the end {Mean(r => r.Fix[10]):0.0} | band sieges {Mean(r => r.Fix[15]):0.0}, given up {Mean(r => r.Fix[14]):0.0}, places starving {Mean(r => r.Fix[13]):0.0}, men starved {Mean(r => r.Fix[11]):0.0}, garrisons driven out {Mean(r => r.Fix[12]):0.0}, bands sent to hold {Mean(r => r.War.Reinforced):0.0}, sieges turned back at a held place {Mean(r => r.War.TurnedBack):0.0}, retaken within 10 days {Mean(r => r.Retaken):0.0} | Shek: took {Mean(r => r.SkTook):0.0} (farms and mines {Mean(r => r.SkTookRes):0.0}), first march on Stack day {Mean(r => r.SkStackDay):0}, feeder turns {Mean(r => r.War.FeedersFirst):0}"));
if (raidsOn)
{
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  raids a run: {Mean(r => r.Raid[0]):0.0} sent, {Mean(r => r.Raid[1]):0.0} bands arrived, {Mean(r => r.Raid[2]):0.0} beat the defenders, {Mean(r => r.Raid[3]):0.0} broke off, {Mean(r => r.Raid[4]):0.0} prisoners freed | not sent: {Mean(r => r.Raid[5]):0.0} no target, {Mean(r => r.Raid[6]):0.0} still out | strays {Mean(r => r.Raid[7]):0.0} | places the raiders hold: start {Mean(r => r.Raid[8]):0.0}, end {Mean(r => r.Raid[9]):0.0}"));
}
{
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  main war: Holy Nation places at the end {Mean(r => r.Raid[10]):0.0}, Shek {Mean(r => r.Raid[11]):0.0}, UC {Mean(r => r.Raid[12]):0.0}; bands lost a run: Holy Nation {Mean(r => r.Raid[13]):0.0}, Shek {Mean(r => r.Raid[14]):0.0}"));
}

if (minor > 0)
    for (int ti = 0; ti < MinorTheatres.All.Length; ti++)
    {
        var t = MinorTheatres.All[ti];
        int i = ti;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  {t.Name} (time scale {minor}): places taken {Mean(r => r.MinorTook[i][0]):0.0} / {Mean(r => r.MinorTook[i][1]):0.0} / {Mean(r => r.MinorTook[i][2]):0.0} (days 1-30/31-60/61-90), battles {Mean(r => r.MinorBattles[i]):0} a run, still moving after day 60 in {results.Count(r => r.MinorLastDay[i] > 60)} of {runs}"));
        foreach (string k in t.Factions)
        {
            var held = results.Select(r => r.MinorHeld[i].GetValueOrDefault(k)).ToList();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"    {k}: places at the end mean {held.Average():0.0}, least {held.Min()}, most {held.Max()}, wiped out in {held.Count(h => h == 0)} of {runs}, bands {Mean(r => r.MinorBands[i].GetValueOrDefault(k)):0.0}"));
        }
    }
if (swamp > 0)
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  the Swamp (time scale {swamp}, war from day {swampFrom}): places taken {Mean(r => r.SwampTook[0]):0.0} / {Mean(r => r.SwampTook[1]):0.0} / {Mean(r => r.SwampTook[2]):0.0} (days 1-30/31-60/61-90), battles {Mean(r => r.SwampBattles):0} a run, still moving after day 60 in {results.Count(r => r.SwampLastDay > 60)} of {runs}, gangs holding turf at the end {Mean(r => r.SwampHolders):0.0} of 6, gang bands at the end {Mean(r => r.SwampBands):0.0} | most turf at the end: {string.Join(", ", results.GroupBy(r => r.SwampTop).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))}"));
Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  marches on held places {Mean(r => r.War.Invasions):0.0} a run, claims {Mean(r => r.War.Claims):0.0}, sieges given up {Mean(r => r.War.SiegesGivenUp):0.0}, overrun {Mean(r => r.War.Overrun):0.0}"));
{
    // the story metrics (design section 12): medians over the runs that had any
    static double Med(IEnumerable<double> xs) { var v = xs.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList(); return v.Count == 0 ? double.NaN : v[v.Count / 2]; }
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  story: arcs {Mean(r => r.Story.Arcs):0} a run, sieges {Mean(r => r.Story.Sieges):0}, siege length median {Med(results.Select(r => r.Story.SiegeDaysMedian)):0.00} days (target 3-10), sieges that ended in a fall {100 * Med(results.Select(r => r.Story.FallShare)):0}% (target <= 20%), captures {Mean(r => r.Story.Captures):0}, flip-backs within 7 days {Mean(r => r.Story.FlipBacks):0.0} a run (target 0), warlord tenure median {Med(results.Select(r => r.Story.WarlordDaysMedian)):0.0} days (target >= 21)"));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  rhythm: wars worn out {Mean(r => r.Exhaustions):0.0} a run, renewed {Mean(r => r.Renewals):0.0}; a major faction loses {Mean(r => r.MajorLossesPerDay):0.00} bands a day"));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  besieging bands wiped near their siege, by: the holder {Mean(r => r.Broken.Defender):0.0}, a third faction {Mean(r => r.Broken.Third):0.0}, wildlife {Mean(r => r.Broken.Fauna):0.0}, unknown {Mean(r => r.Broken.None):0.0} a run"));
}
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  Holy Nation lost every base in {results.Count(r => r.NoBaseDay[0] > 0)}, Shek in {results.Count(r => r.NoBaseDay[2] > 0)} | falsifiers {results.Sum(r => r.Falsifiers)}"));
Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  the Hub{(hub ? " (theatre on)" : "")}: Holy Nation took {Mean(r => r.HnHubTook):0.0}, Shek {Mean(r => r.SkHubTook):0.0} per run | moving after day 60 in {results.Count(r => r.HubLastDay > 60)} of {runs} | raid parties {Mean(r => r.RaidParties):0.0} a run"));
if (edgesPath.Length > 0)
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  roads: {roadsMatched.Matched} edges on the map ({roadsMatched.Missed} not matched){(cutRoads ? $" | cut roads cost {Mean(r => r.CutHours) / 24:0} place-days of output a run, cutters found {Mean(r => r.Cutters):0}, roads closed by camps {Mean(r => r.BandBlocks):0}" : "")}"));
if (motives)
{
    // the motive falsifier: a taking with no reason is a failure of the rules, so their share should be small
    var names = Enum.GetNames<Motive>();
    long all = results.Sum(r => r.TookFor.Sum());
    string Share(int m) => all == 0 ? "0" : (100.0 * results.Sum(r => r.TookFor[m]) / all).ToString("0", CultureInfo.InvariantCulture);
    Console.WriteLine("  targets chosen by motive (per run): " + string.Join(", ", names.Select((n, m) => $"{n} {results.Average(r => r.PickedFor[m]):0}")));
    Console.WriteLine("  takings by motive (%): " + string.Join(", ", names.Select((n, m) => $"{n} {Share(m)}")) + $" of {all}");
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  expansion targets passed over for no motive: {Mean(r => r.NoMotive):0} a run"));
}

Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"  siege news per run: {Mean(r => r.SiegeEnds):0.0} ends told, {Mean(r => r.SiegeEndsEarly):0.0} of them while others still besieged | {Mean(r => r.SiegeEndsUntold):0.0} sieges ended with no news"));
return;

RunResult Run(ulong s)
{
    var w = new World();
    w.Rng.State = s == 0 ? 1 : unchecked(s * 0x9E3779B97F4A7C15UL);
    w.Cfg.Speed = Lore.GameSpeed;
    w.Cfg.WarlordsSurvive = reference <= 0;            // F1, as the game runs it
    w.Cfg.ReferenceCombat = reference > 0;
    IRelations rel = map.Build(w);
    if (swamp > 0)
    {
        SwampTheatre.Apply(w);
        rel = new SwampRelations(rel, w, () => w.Now >= swampFrom * 24.0);
    }
    if (minor > 0) foreach (var t in MinorTheatres.All) t.Apply(w);
    if (edgesPath.Length > 0) roadsMatched = RoadFile.Load(edgesPath, w);
    var war = reference > 0 ? Lore.ReferenceWar(reference) : Lore.War(motives, hub, plans, supply);
    if (swamp > 0) war.LeaveOut.Add((SwampTheatre.Center, SwampTheatre.Radius));
    if (noFeeders) war.FeedersFirst = false;
    var economy = new Economy(Lore.Economy(cutRoads));
    w.AddModule(economy);                     // before Warfare: income counts before it spends
    w.AddModule(new Slavery());
    w.AddModule(new Fauna());
    var warfare = new Warfare(war);
    w.AddModule(warfare);
    if (swamp > 0) w.AddModule(new Warfare(SwampTheatre.War(swamp)));
    if (minor > 0) foreach (var t in MinorTheatres.All) w.AddModule(new Warfare(t.War(minor)));
    Raids? raids = raidsOn ? new Raids(RaidRules.Config()) : null;
    if (raids != null) w.AddModule(raids);
    w.StartNew();
    Scenario(w);

    var r = new RunResult { Seed = s };
    int[] raiderIdx = [.. RaidRules.Config().Rules.Select(x => w.FindFaction(x.Faction)).Where(x => x >= 0)];
    r.Raid[8] = w.Places.Count(p => raiderIdx.Contains(p.Owner));
    var story = new WarStory();
    int fHn = w.FindFaction(kHn), fUc = w.FindFaction(kUc), fSk = w.FindFaction(kShek), fSt = w.FindFaction(kSt), fTg = w.FindFaction(kTg);
    int[] owner0 = [.. w.Places.Select(p => p.Owner)];
    int[] lastHeld = [.. owner0];
    int os = w.Places.FindIndex(p => p.Name == "Okran's Shield");
    long lastSeq = 0;
    var told = new HashSet<int>();                    // places the news last called besieged
    var tookDay = new Dictionary<int, (int Day, int F)>();   // who took each place last, and when
    double clock = 0;
    var sw = System.Diagnostics.Stopwatch.StartNew();
    using var snaps = snapPath.Length > 0 && s == firstSeed ? new StreamWriter(snapPath) : null;
    for (int day = 1; day <= days; day++)
    {
        snaps?.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
        {
            day,
            places = w.Places.Select(p => new { p.Name, X = p.Pos.X, Z = p.Pos.Y, Kind = p.Kind.ToString(), Owner = p.Owner < 0 ? "" : w.Factions[p.Owner].Key, First = owner0[p.Id] < 0 ? "" : w.Factions[owner0[p.Id]].Key }),
            sieges = w.Bands.Where(b => b.Alive && b.State == BandState.Siege).Select(b => new { b.Target, Faction = w.Factions[b.Faction].Key }).Distinct(),
            marches = w.Bands.Where(b => b.Alive && b.State == BandState.Moving && b.Target >= 0 && b.Role is BandRole.Invader or BandRole.Traveller)
                .Select(b => new { Role = b.Role.ToString(), Faction = w.Factions[b.Faction].Key, X = b.Pos.X, Z = b.Pos.Y, b.Target, b.Home }),
            plans = warfare.OpenPlans(w).Select(p => new { p.From, p.Target, Faction = w.Factions[p.Faction].Key }),
        }));
        for (int h = 0; h < 24; h++)
        {
            clock += 1;
            w.Advance(clock, rel);
            story.Read(w);
            foreach (var e in w.Events)
            {
                if (e.Seq <= lastSeq) continue;
                lastSeq = e.Seq;
                // sieges as the news tells them: every one begun should end once, and "over" only when nobody besieges the place any more
                if (e.Type == EventType.SiegeBegan) told.Add(e.Place);
                if (e.Type == EventType.Capture || e.Key == "overrun") told.Remove(e.Place);   // it fell
                if (e.Key is "siege_end" or "siege_broken")
                {
                    r.SiegeEnds++;
                    if (w.BesiegedPlaces().Contains(e.Place)) r.SiegeEndsEarly++;
                    told.Remove(e.Place);
                }
                if (w.PlaceById(e.Place) is not { } n) continue;
                bool Big(int f) => f >= 0 && war.FactionKeys.Contains(w.Factions[f].Key);
                if (e.Type == EventType.Capture && e.A >= 0) { if (tookDay.TryGetValue(n.Id, out var was) && was.F != e.A && day - was.Day <= 10) r.Retaken++; tookDay[n.Id] = (day, e.A); }
                if (e.Type == EventType.Capture && e.A == fSk) { r.SkTook++; if (n.Kind == PlaceKind.Resource) r.SkTookRes++; }
                if (e.Type == EventType.Invasion && e.Key == "march" && e.A == fSk && n.Name == "Stack" && r.SkStackDay == 0) r.SkStackDay = day;
                if (e.Type == EventType.Capture && Big(e.A)) { r.Fix[day <= 30 ? 0 : 1]++; if (n.Kind == PlaceKind.Base) r.Fix[2]++; }
                if (e.Type == EventType.Invasion && e.Key == "march" && Big(e.A)) r.Fix[day <= 30 ? 3 : 4]++;
                if (swamp > 0 && Vector2.Distance(n.Pos, SwampTheatre.Center) <= SwampTheatre.Radius)
                {
                    if (e.Type == EventType.Capture) { r.SwampTook[Math.Min(2, (day - 1) / 30)]++; r.SwampLastDay = day; }
                    if (e.Type == EventType.Battle) r.SwampBattles++;
                }
                if (minor > 0)
                    for (int ti = 0; ti < MinorTheatres.All.Length; ti++)
                    {
                        var t = MinorTheatres.All[ti];
                        if (!t.Holds(n.Pos) || (e.A >= 0 && !t.Factions.Contains(w.Factions[e.A].Key))) continue;
                        if (e.Type == EventType.Capture) { r.MinorTook[ti][Math.Min(2, (day - 1) / 30)]++; r.MinorLastDay[ti] = day; }
                        if (e.Type == EventType.Battle) r.MinorBattles[ti]++;
                    }
                // falsifiers, measured from what happened, not from the rule's own code; "took a UC place" = the UC held it last
                int prevHeld = e.B >= 0 ? e.B : lastHeld[n.Id];
                bool onBast = Vector2.Distance(n.Pos, bastCenter) <= bastRadius;
                if (e.Type == EventType.Capture && e.A == fSk && prevHeld == fUc) Fals(w, e, day);
                if (e.Type == EventType.Capture && e.A == fHn && (e.B == fUc || n.OrigOwner == fUc) && !onBast && prevHeld == fUc) Fals(w, e, day);
                if (e.Type == EventType.Capture && n.Kind != PlaceKind.Base && Vector2.Distance(n.Pos, Lore.HubCenter) <= Lore.HubRadius
                    && (e.A == fHn || e.A == fSk))
                {
                    if (e.A == fHn) r.HnHubTook++; else r.SkHubTook++;
                    r.HubLastDay = day;
                }

                if (onBast && e.Type == EventType.Capture && (e.A == fHn || e.A == fUc))
                {
                    if (e.A == fHn) r.HnBastTook++; else r.UcBastTook++;
                    r.BastLastDay = day;
                }

                if (e.Type == EventType.Invasion && e.A == fUc)
                {
                    // as the reference counts them: Blister Hill; anything but Okran's Shield outside Bast; and, unless it is a Bast border
                    // invasion, a place the Holy Nation held strongly
                    if (n.Name == "Blister Hill") Fals(w, e, day);
                    // since 0.14.1 the farms and mines that supply Okran's Shield are fair game too (the two nearest within 30,000: FeedersFirst)
                    bool feedsShield = w.Places.Find(x => x.Name == "Okran's Shield") is { } shield && n.Kind == PlaceKind.Resource
                        && w.Places.Where(x => x.Kind == PlaceKind.Resource && x.Id != shield.Id && Vector2.Distance(x.Pos, shield.Pos) <= war.FeederRange)
                            .OrderBy(x => Vector2.DistanceSquared(x.Pos, shield.Pos)).ThenBy(x => x.Id).Take(war.FeederCount).Any(x => x.Id == n.Id);
                    if (n.Name != "Okran's Shield" && !onBast && !feedsShield) Fals(w, e, day);
                    if ((n.Name != "Okran's Shield" && onBast) || feedsShield) { }
                    else if (n.Owner == fHn && w.SettledPower(n.Id, fHn) >= ucWeakBelow) Fals(w, e, day);
                }

                if (e.Type == EventType.Invasion && (e.A == fSt || e.A == fTg)) Fals(w, e, day);
                if (n.Name == "Okran's Shield" && e.A == fUc && e.Type == EventType.Capture && r.UcOsTook == 0) r.UcOsTook = day;
                if (n.Name == "Stack" && e.A == fSk && e.Type == EventType.Capture && r.StackFell == 0) r.StackFell = day;
            }

            var besieged = w.BesiegedPlaces();
            foreach (int id in told.Where(id => !besieged.Contains(id)).ToList()) { told.Remove(id); r.SiegeEndsUntold++; }
            foreach (var p in w.Places) if (p.Owner >= 0) lastHeld[p.Id] = p.Owner;
        }

        if (day > days - 30 && os >= 0) r.OsPowLate += w.SettledPower(os, fHn) / 30.0;
        int[] majors = [fHn, fUc, fSk];
        for (int k = 0; k < 3; k++)
            if (majors[k] >= 0 && r.NoBaseDay[k] == 0 && !w.Places.Any(p => p.Owner == majors[k] && p.Kind == PlaceKind.Base)) r.NoBaseDay[k] = day;
        if (day is 30 or 60 or 90)
        {
            int held = 0, total = 0;
            for (int i = 0; i < w.Places.Count; i++)
            {
                if (Vector2.Distance(w.Places[i].Pos, bastCenter) > bastRadius || (owner0[i] != fUc && owner0[i] != fHn)) continue;
                total++;
                if (w.Places[i].Owner == fUc) held++;
            }

            r.UcBast[day / 30 - 1] = held;
            r.BastTotal = total;
        }
    }

    r.Ms = sw.ElapsedMilliseconds;
    r.Story = story.Metrics();
    r.Exhaustions = story.Exhaustions;
    r.Broken = (story.BrokenByDefender, story.BrokenByThird, story.BrokenByFauna, story.BrokenByNone);
    r.Renewals = story.Renewals;
    r.MajorLossesPerDay = new[] { fHn, fUc, fSk }.Where(f => f >= 0).Sum(f => w.Factions[f].Lost) / 3.0 / days;
    if (storyPath.Length > 0 && s == firstSeed)
        File.WriteAllText(storyPath, $"War story, seed {s}, {days} days\n\n" + story.Render() + "\n--- line by line ---\n" + string.Join("\n", story.Lines) + "\n");
    r.TookFor = [.. warfare.Fired.TookFor];
    r.PickedFor = [.. warfare.Fired.PickedFor];
    r.NoMotive = warfare.Fired.NoMotive;
    r.CutHours = economy.CutHours;
    r.RaidParties = warfare.Fired.RaidParties;
    r.War = warfare.Fired;
    if (w.Roads != null) (r.Cutters, r.BandBlocks) = (w.Roads.CuttersFound, w.Roads.BlockedByBand);
    if (swamp > 0)
    {
        var turf = w.Places.Where(p => Vector2.Distance(p.Pos, SwampTheatre.Center) <= SwampTheatre.Radius && SwampTheatre.Turf.Any(t => t.Place == p.Name)).ToList();
        var by = turf.Where(p => p.Owner >= 0).GroupBy(p => p.Owner).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
        r.SwampHolders = by.Count;
        r.SwampTop = by.Count == 0 ? "nobody" : $"{w.Factions[by[0].Key].Name} x{by[0].Count()}";
        r.SwampBands = w.Bands.Count(b => b.Alive && b.Owner == SwampTheatre.Name);
    }

    if (minor > 0)
        for (int ti = 0; ti < MinorTheatres.All.Length; ti++)
        {
            var t = MinorTheatres.All[ti];
            foreach (string k in t.Factions)
            {
                int f = w.FindFaction(k);
                r.MinorHeld[ti][k] = f < 0 ? 0 : w.Places.Count(p => p.Owner == f && t.Holds(p.Pos));
                r.MinorBands[ti][k] = f < 0 ? 0 : w.Bands.Count(b => b.Alive && b.Faction == f && b.Owner == t.Name);
            }
        }

    r.Fix[5] = w.Bands.Count(b => b.Alive);
    r.Fix[6] = w.Bands.Count(b => b.Alive && b.Role == BandRole.Garrison);
    r.Fix[7] = warfare.Fired.ReadyToFall;
    r.Fix[8] = warfare.Fired.Overrun;
    r.Fix[9] = raids?.NoRoom ?? 0;
    r.Fix[11] = warfare.Fired.Starved;
    r.Fix[12] = warfare.Fired.DrivenOut;
    r.Fix[13] = warfare.Fired.Starving;
    r.Fix[14] = warfare.Fired.SiegesGivenUp;
    r.Fix[15] = warfare.Fired.Sieges;
    r.Fix[10] = w.Places.Count(p => p.Owner >= 0 && p.Owner != p.OrigOwner);
    if (raids != null)
        (r.Raid[0], r.Raid[1], r.Raid[2], r.Raid[3], r.Raid[4], r.Raid[5], r.Raid[6], r.Raid[7]) =
            (raids.Sent, raids.Arrived, raids.Sacked, raids.Left, raids.Freed, raids.NoTarget, raids.StillOut, raids.Strays);
    r.Raid[9] = w.Places.Count(p => raiderIdx.Contains(p.Owner));
    int Fx(string key) => w.FindFaction(key);
    r.Raid[10] = w.Places.Count(p => p.Owner == Fx(Lore.HolyNation));
    r.Raid[11] = w.Places.Count(p => p.Owner == Fx(Lore.Shek));
    r.Raid[12] = w.Places.Count(p => p.Owner == Fx(Lore.UnitedCities));
    r.Raid[13] = Fx(Lore.HolyNation) >= 0 ? w.Factions[Fx(Lore.HolyNation)].Lost : 0;
    r.Raid[14] = Fx(Lore.Shek) >= 0 ? w.Factions[Fx(Lore.Shek)].Lost : 0;
    return r;

    // a lore check that failed: counted, and with DL_FALSIFIERS=1 printed with the event behind it
    void Fals(World world, WorldEvent e, int day)
    {
        r.Falsifiers++;
        if (Environment.GetEnvironmentVariable("DL_FALSIFIERS") == "1") Console.WriteLine($"  FALSIFIER seed {s} day {day}: {world.Say(e)}");
    }
}

void Scenario(World w)
{
    // RivalryCore#33's set-ups; each changes only the starting state
    if (scenario.Length == 0) return;
    int fSk = w.FindFaction(kShek), fHn = w.FindFaction(kHn);
    int squin = w.Places.FindIndex(p => p.Name == "Squin"), admag = w.Places.FindIndex(p => p.Name == "Admag");
    if (fSk < 0 || fHn < 0 || squin < 0 || admag < 0) return;
    if (scenario == "stack")
    {
        // the Shek arrive strong: 8 more bands at Squin and Admag, a full store of food and arms
        for (int k = 0; k < 8; k++)
        {
            var at = w.Places[k % 2 == 1 ? admag : squin];
            w.SpawnBand(fSk, at.Id, BandRole.Garrison, at.Pos, "warfare");
        }

        if (Economy.Of(w) is { } e) { e.Food[fSk] += 500; e.Arms[fSk] = 500; }
        return;
    }

    // ease: the Shek already hold the 5 Holy places nearest Squin, 3 bands each; Okran's Shield starts without a garrison
    foreach (var p in w.Places.Where(p => p.Owner == fHn && p.Kind != PlaceKind.Lair).OrderBy(p => Vector2.Distance(p.Pos, w.Places[squin].Pos)).Take(5).ToList())
    {
        foreach (var b in w.Bands.Where(b => b.Alive && b.Faction == fHn && w.Settled(b, p.Id)).ToList()) w.Kill(b);
        p.Owner = fSk;
        for (int k = 0; k < 3; k++) w.SpawnBand(fSk, p.Id, BandRole.Garrison, p.Pos, "warfare");
    }

    int os = w.Places.FindIndex(p => p.Name == "Okran's Shield");
    if (os >= 0) foreach (var b in w.Bands.Where(b => b.Alive && b.Faction == fHn && w.Settled(b, os)).ToList()) w.Kill(b);
}

sealed class RunResult
{
    public int SiegeEnds, SiegeEndsEarly, SiegeEndsUntold;
    public ulong Seed;
    public int[] SwampTook = new int[3];
    public double[] Raid = new double[16];
    public double[] Fix = new double[16];
    public int Retaken, SkTook, SkTookRes, SkStackDay;
    public int[][] MinorTook = [new int[3], new int[3], new int[3], new int[3]];
    public int[] MinorLastDay = new int[4], MinorBattles = new int[4];
    public Dictionary<string, int>[] MinorHeld = [[], [], [], []], MinorBands = [[], [], [], []];
    public int SwampLastDay, SwampBattles, SwampHolders, SwampBands;
    public string SwampTop = "";
    public (int Arcs, int Sieges, double SiegeDaysMedian, double FallShare, int Captures, int FlipBacks, double WarlordDaysMedian) Story;
    public int Exhaustions, Renewals;
    public (int Defender, int Third, int Fauna, int None) Broken;
    public double MajorLossesPerDay;
    public int[] UcBast = [0, 0, 0];
    public int BastTotal, HnBastTook, UcBastTook, BastLastDay, UcOsTook, StackFell, Falsifiers;
    public int[] NoBaseDay = [0, 0, 0];
    public double OsPowLate;
    public long Ms;
    /// <summary>Takings by motive (all None without --motives), and expansion targets passed over for having none.</summary>
    public long[] TookFor = [], PickedFor = [];
    public long NoMotive;
    /// <summary>Place-hours a place produced nothing because its road home was cut.</summary>
    public double CutHours;
    /// <summary>The Hub circle (non-base places): takings by the Holy Nation and the Shek, the last day one changed hands; raid parties sent.</summary>
    public int HnHubTook, SkHubTook, HubLastDay;
    public long RaidParties;
    public Warfare.Counts War = new();
    /// <summary>Places found cutting a faction's road home, and roads closed by a camped band (counted per supply check).</summary>
    public long Cutters, BandBlocks;
}

/// <summary>
/// Logistics Core's edges for the map (made from the game's data with LogisticsEdges, kept outside the repo): E lines with each end's name
/// and position. An end is the map's place of that name within 2,000 units, else the nearest place within 2,000.
/// </summary>
static class RoadFile
{
    public static (int Matched, int Missed) Load(string path, World w)
    {
        var roads = new Roads();
        int matched = 0, missed = 0;
        int Find(string name, float x, float z)
        {
            var at = new Vector2(x, z);
            int best = -1;
            float bd = 2000;
            foreach (var p in w.Places)
            {
                float d = Vector2.Distance(p.Pos, at);
                if (d > 2000) continue;
                if (p.Name == name) return p.Id;
                if (d < bd) (bd, best) = (d, p.Id);
            }

            return best;
        }

        float F(string v) => float.Parse(v, CultureInfo.InvariantCulture);
        foreach (string line in File.ReadLines(path))
        {
            string[] t = line.TrimEnd('\r', '\n').Split('\t');
            if (t.Length < 9 || t[0] != "E") continue;
            int a = Find(t[1], F(t[2]), F(t[3])), b = Find(t[4], F(t[5]), F(t[6]));
            if (a < 0 || b < 0 || roads.Add(a, b, F(t[7]), t[8] == "Overland") < 0) { missed++; continue; }
            matched++;
        }

        w.Roads = roads;
        return (matched, missed);
    }
}

/// <summary>
/// The map file: factions, hostile pairs, factions hostile to the player, and places, as the reference's export wrote them.
/// </summary>
sealed class MapFile : IRelations
{
    readonly List<string[]> _factions = [], _places = [];
    readonly List<(string, string)> _hostile = [];
    readonly HashSet<string> _vsPlayer = [];
    bool[,] _enemy = new bool[0, 0];
    bool[] _player = [];

    public static MapFile Read(string path)
    {
        var m = new MapFile();
        foreach (string line in File.ReadLines(path))
        {
            string[] t = line.TrimEnd('\r', '\n').Split('\t');
            switch (t[0])
            {
                case "F" when t.Length >= 7: m._factions.Add(t); break;
                case "H" when t.Length >= 3: m._hostile.Add((t[1], t[2])); break;
                case "P" when t.Length >= 2: m._vsPlayer.Add(t[1]); break;
                case "N" when t.Length >= 8: m._places.Add(t); break;
            }
        }

        if (m._factions.Count == 0 || m._places.Count == 0) throw new InvalidDataException($"no factions or places in {path}");
        return m;
    }

    public MapFile Build(World w)
    {
        GameMap.Build(w, [.. _factions.Select(f => new MapFaction(f[1], f[2], f[3] == "1", f[4] == "1", f[5] == "1",
            float.Parse(f[6], CultureInfo.InvariantCulture)))], []);
        int n = w.Factions.Count;
        _enemy = new bool[n, n];
        _player = new bool[n];
        foreach (var (a, b) in _hostile)
            if (w.FindFaction(a) is >= 0 and var ia && w.FindFaction(b) is >= 0 and var ib) _enemy[ia, ib] = _enemy[ib, ia] = true;
        for (int i = 0; i < n; i++) _player[i] = _vsPlayer.Contains(w.Factions[i].Key);
        var towns = _places.Select(t => new MapTown(t[1], t[2],
            new Vector2(float.Parse(t[3], CultureInfo.InvariantCulture), float.Parse(t[4], CultureInfo.InvariantCulture)),
            int.Parse(t[5], CultureInfo.InvariantCulture), t[6] == "-" ? null : t[6], t[7] == "1")).ToList();
        GameMap.Build(w, [], towns);
        return this;
    }

    public bool Hostile(int a, int b) => a >= 0 && b >= 0 && a < _player.Length && b < _player.Length && _enemy[a, b];

    public bool HostileToPlayer(int faction) => faction >= 0 && faction < _player.Length && _player[faction];
}
