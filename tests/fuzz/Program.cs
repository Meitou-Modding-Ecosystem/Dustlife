// Dustlife for Meitou: the fuzz harness. Author: PZA. Licence: GPLv3 or later. Never shipped; it never starts the game.
//   squads.handover  Squads.Sync (the hand-over to the game's squads) on random worlds, players, loads, moves, deaths and refusals, on a game
//                    that can or can't take a squad back, with code-mod API 2 or 3: never more squads than the cap; every squad's band alive
//                    and external, every external band with its squad; a band given back is alive and Dustlife's again, and not handed over
//                    again inside its cool-down; nothing given back where the game can't; on API 2 a loaded squad is never left held and a
//                    stand-in never left loose, on API 3 the hold is never touched; every squad handed over is still in the game, lost or
//                    given back
//   save.read        WorldSave.Read on damaged saves of a small war with every module: refused only with InvalidDataException, and then the
//                    world it was to load into is untouched; an undamaged save always loads
//   twr.read         WastelandLink.Read (the overruns waiting for TWR's town-fell) on damaged sections: only the errors the system catches
//                    (InvalidDataException, EndOfStreamException, IOException); what it keeps is bounded, for places in the world
//   outlaw.strike    OutlawLink.Step (war bands scatter TWR outlaw camps) against a TWR stand-in whose outlaws get known, are wounded,
//                    change boss and say "not now" at random, with clock jumps: never an unknown, wounded or downed outlaw, never inside the
//                    first 7 days of its boss (or before TWR's StrikableAfter), never twice in 30 days
//   outlaw.read      OutlawLink.Read on damaged sections: only InvalidDataException, EndOfStreamException or IOException
//   towns.watch      TownWatch.Poll on random version switches (same holder, another holder, a faction outside the war, back again): a
//                    place changes hands and the news says so exactly when the new version's holder differs; a same-holder switch (Shark's
//                    clan versions) changes nothing, sends no band away and says nothing; every switch is counted
//   link.read        LinkSave.Read (both link sections after the war) on links holding an earlier load, with either section damaged: it never
//                    throws; what it reports is what the links hold; a damaged overrun section keeps neither, a damaged outlaw section
//                    keeps the overruns; two good sections keep 2 overruns and 3 times
//   links.late       LateBind.Step (the TWR and Composer links bind on their own clock, news or not) with the other mod turning up at a
//                    random hour or never, lookups that throw, clock jumps forward and back (loads): bound within the retry hour of the mod
//                    being there on a steady clock, at once after the clock goes back, said exactly once, never looked up more than once
//                    per retry hour of steady clock
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using PZA.MeitouUi.Fuzz;

static class Program
{
    static int Main(string[] a) => PzaFuzz.Run("Dustlife for Meitou", a,
    [
        new("squads.handover", 3000, HandOver, fz =>
        {
            foreach (var rule in new[] { "handed", "lost", "done", "back.far", "back.goal", "back.refused", "loose", "held.again", "cooldown.kept" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("save.read", 1500, SaveRead, fz => fz.Expect(fz.Counted("refused") > 0 && fz.Counted("loaded") > 0, "save.read never refused or never loaded")),
        new("twr.read", 20000, TwrRead, fz => fz.Expect(fz.Counted("kept") > 0, "twr.read never kept a row")),
        new("outlaw.strike", 2000, OutlawStrike, fz =>
        {
            foreach (var rule in new[] { "struck", "notnow", "unknown", "young", "cooling", "down", "away" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("outlaw.read", 20000, OutlawRead),
        new("link.read", 10000, LinkRead, fz =>
        {
            foreach (var rule in new[] { "clean", "twr.damaged", "outlaw.damaged" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("war.rhythm", 1500, WarRhythmFuzz, fz =>
        {
            foreach (var rule in new[] { "exhausted", "truce", "renewed", "resting", "saved" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("towns.watch", 2000, TownsWatch, fz =>
        {
            foreach (var rule in new[] { "same", "moved", "emptied", "unchanged" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("links.late", 20000, LinksLate, fz =>
        {
            foreach (var rule in new[] { "bound", "never", "threw", "back" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("siege.clock", 1500, SiegeClock, fz =>
        {
            foreach (var rule in new[] { "invested", "starving", "ready", "lifted", "overrun", "heldfire", "stale", "fed", "boughtout", "columnsent", "columnin", "columnlost", "revealed" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
    ]);

    // ------------------------------------------------------------------------------------------------------------------------ links.late

    static void LinksLate(PzaFuzz fz)
    {
        var b = new LateBind();
        double appears = fz.Chance(0.15) ? double.PositiveInfinity : fz.Range(0, 200);
        if (double.IsPositiveInfinity(appears)) fz.Count("never");
        double h = fz.Range(0, 50), lastTry = double.NegativeInfinity;
        int said = 0, tries = 0;
        bool thrown = false;
        for (int i = 0, n = fz.Int(1, 400); i < n; i++)
        {
            bool wasBound = b.Bound;
            bool back = fz.Chance(0.02);
            h = back ? fz.Range(0, h) : h + (fz.Chance(0.05) ? fz.Range(0, 48) : fz.Range(0, 0.5));
            double prevTry = lastTry;
            if (back && h < prevTry) fz.Count("back");
            bool throws = fz.Chance(0.05);
            bool looked = false;
            bool ok = b.Step(h, () =>
            {
                looked = true;
                if (throws) { thrown = true; throw new InvalidOperationException("lookup broke"); }
                return h >= appears;
            });
            if (looked)
            {
                tries++;
                fz.Expect(h < lastTry || h - lastTry >= LateBind.RetryHours, $"looked again {h - lastTry:0.###} h after the last look (cap {LateBind.RetryHours})");
                lastTry = h;
            }

            if (ok)
            {
                said++;
                fz.Expect(h >= appears && !throws, $"said bound at {h:0.##} with the mod there from {appears:0.##}, throws {throws}");
            }

            bool should = h >= appears && !wasBound && !throws && (h < prevTry || h - prevTry >= LateBind.RetryHours);
            fz.Expect(!should || looked, $"did not look at {h:0.##} though the mod was there and the retry hour had passed");
            if (h < prevTry && !wasBound) fz.Expect(looked, $"the clock went back to {h:0.##} and it did not look again at once");
        }

        if (thrown) fz.Count("threw");
        fz.Expect(said <= 1, $"said bound {said} times");
        fz.Expect(said == (b.Bound ? 1 : 0), $"bound {b.Bound} but said {said} times");
        fz.Expect(b.Tries == tries, $"Tries {b.Tries}, looked {tries} times");
        if (b.Bound) fz.Count("bound");
    }

    // ----------------------------------------------------------------------------------------------------------------------- towns.watch

    static readonly MapFaction[] WatchFactions =
        [new("hn", "Holy Nation", false, false), new("sk", "Shek", false, false), new("beak", "Beak Things", true, false)];

    static void TownsWatch(PzaFuzz fz)
    {
        var w = new World();
        string[] keys = ["stack", "farm", "squin"];
        GameMap.Build(w, WatchFactions,
        [
            new("stack", "Stack", Vector2.Zero, 2, "hn"), new("farm", "Holy Farm", new Vector2(20000, 0), 3, "hn"),
            new("squin", "Squin", new Vector2(60000, 0), 2, "sk"),
        ]);
        w.AddModule(new Warfare(new WarfareConfig()));
        w.StartNew();
        var watch = new TownWatch();
        var seen = new Dictionary<string, TownVersion> { ["stack"] = new("", "hn"), ["farm"] = new("", "hn"), ["squin"] = new("", "sk") };
        watch.Prime(seen.Select(kv => (kv.Key, kv.Value)));
        var rel = new Relations((0, 1));
        string?[] holders = ["hn", "sk", "outsider", null];
        long switches = 0;
        for (int step = 0; step < 25; step++)
        {
            string key = keys[fz.Int(0, keys.Length - 1)];
            var was = seen[key];
            var now = new TownVersion(fz.Chance(0.5) ? was.Version + "x" : was.Version, holders[fz.Int(0, holders.Length - 1)]);
            if (now == was) { fz.Count("unchanged"); continue; }
            int id = w.FindPlace(key);
            int ownerBefore = w.Places[id].Owner;
            int want = now.Faction is null ? -1 : w.FindFaction(now.Faction);
            int events = w.Events.Count;
            int settled = w.Bands.Count(b => b.Alive && w.Settled(b, id));
            var changed = watch.Poll(w, [(key, now)], rel);
            seen[key] = now;
            switches++;
            fz.Expect(watch.Switches == switches, $"every switch is counted ({watch.Switches} of {switches})");
            if (want == ownerBefore)
            {
                fz.Count("same");
                fz.Expect(changed.Count == 0 && w.Places[id].Owner == ownerBefore && w.Events.Count == events
                    && w.Bands.Count(b => b.Alive && w.Settled(b, id)) == settled,
                    $"{key}: a new version held by the same faction changed nothing and said nothing");
            }
            else
            {
                fz.Count(want < 0 ? "emptied" : "moved");
                fz.Expect(changed.SequenceEqual([id]) && w.Places[id].Owner == want, $"{key} went to {want} (holder {now.Faction})");
                fz.Expect(w.Events.Skip(events).Count(e => e.Key is "town_changed" or "town_emptied") == 1, $"{key}: the news says it once");
                fz.Expect(!w.Bands.Any(b => b.Alive && b.Faction != want && w.Settled(b, id)), $"{key}: no band of another faction stays settled");
            }
        }
    }

    // ----------------------------------------------------------------------------------------------------------------------- war.rhythm

    /// <summary>
    /// F1 war rhythm with random strengths and losses: the phase moves only offensive -> exhausted -> truce -> offensive; exhausted only at
    /// W >= ExhaustedAt; a truce only after the minimum days and at W <= RestedAt; a resting faction starts no march; weariness never below 0;
    /// a save and load in the middle keeps the phase, the weariness and the losses counted.
    /// </summary>
    static void WarRhythmFuzz(PzaFuzz fz)
    {
        float halfDays = fz.Chance(0.5) ? 7 : (float)fz.Range(1, 10);
        World Make(out Warfare war)
        {
            var w = new World();
            w.Rng.State = 21;
            w.AddFaction("hn", "Holy Nation", false, false);
            w.AddFaction("sk", "Shek", false, false);
            w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, 0);
            w.AddPlace("squin", "Squin", new Vector2(40000, 0), PlaceKind.Base, 3, 1);
            // a random fade: at the default 7 days the minimum days exhausted never bind (7 * log2(0.5 / 0.2) = 9.25 days > 5), so a faster
            // fade is needed to test that guard at all
            war = new Warfare(new WarfareConfig { SeedGarrisons = false, Rhythm = true, WearinessHalfDays = halfDays });
            w.AddModule(war);
            w.StartNew();
            return w;
        }

        var w = Make(out var war);
        var rel = new SiegeRel(0, 1);
        for (int f = 0; f < 2; f++)
            for (int k = fz.Int(1, 16); k > 0; k--) w.SpawnBand(f, f, BandRole.Garrison, w.Places[f].Pos, "warfare");
        var last = new WarPhase[2];
        bool saved = false;
        for (int t = fz.Int(24, 24 * 60); t > 0; t--)
        {
            for (int f = 0; f < 2; f++)
            {
                if (fz.Chance(0.03))                                                           // a loss: one of its bands dies far away
                    if (w.FindBand(w.SpawnBand(f, -1, BandRole.Garrison, new Vector2(0, 900000 + t), "warfare")) is { } b) w.Kill(b);
                if (fz.Chance(0.02)) w.SpawnBand(f, f, BandRole.Garrison, w.Places[f].Pos, "warfare");   // recruits
            }

            long seq = w.Events.Count == 0 ? -1 : w.Events[^1].Seq;
            var before = new[] { war.Fs[0].Phase, war.Fs[1].Phase };
            var since = new[] { war.Fs[0].PhaseSince, war.Fs[1].PhaseSince };
            for (int q = 0; q < 4; q++) w.Tick(0.25f, rel);
            for (int f = 0; f < 2; f++)
            {
                var s = war.Fs[f];
                fz.Expect(s.Weariness >= 0 && double.IsFinite(s.Weariness), $"weariness {s.Weariness}");
                if (s.Phase != before[f])
                {
                    // one step forward round the cycle, or two in the same hour (a truce ends and the faction, still losing bands, wears out again)
                    bool ok = (before[f], s.Phase) is (WarPhase.Offensive, WarPhase.Exhausted) or (WarPhase.Exhausted, WarPhase.Truce) or (WarPhase.Truce, WarPhase.Offensive)
                        or (WarPhase.Truce, WarPhase.Exhausted);
                    fz.Expect(ok, $"phase jumped {before[f]} -> {s.Phase}");
                    if (before[f] == WarPhase.Truce && s.Phase == WarPhase.Exhausted) fz.Count("renewed");
                    if (s.Phase == WarPhase.Exhausted) { fz.Count("exhausted"); fz.Expect(s.Weariness >= war.Cfg.ExhaustedAt * Math.Pow(0.5, 1.0 / (24 * halfDays)) - 1e-9, $"exhausted at W {s.Weariness:0.000}"); }   // at most an hour of fading since
                    if (s.Phase == WarPhase.Truce)
                    {
                        fz.Count("truce");
                        fz.Expect(s.Weariness <= war.Cfg.RestedAt + 1e-9, $"a truce at W {s.Weariness:0.00}");
                        fz.Expect(w.Now - since[f] >= 24 * war.Cfg.MinExhaustedDays - 1, $"a truce after {(w.Now - since[f]) / 24:0.0} days exhausted");
                    }
                    if (s.Phase == WarPhase.Offensive) fz.Count("renewed");
                }

                if (war.Resting(f)) fz.Count("resting");
            }

            foreach (var e in w.Events.Where(e => e.Seq > seq && e.Type == EventType.Invasion))
                fz.Expect(before[e.A] == WarPhase.Offensive || war.Fs[e.A].Phase == WarPhase.Offensive, $"faction {e.A} marched while {before[e.A]}");

            if (!saved && (war.Fs[0].Phase != WarPhase.Offensive || war.Fs[1].Phase != WarPhase.Offensive) && fz.Chance(0.3))
            {
                saved = true;
                using var ms = new MemoryStream();
                WorldSave.Write(w, ms);
                ms.Position = 0;
                var w2 = Make(out var war2);
                WorldSave.Read(w2, ms);
                for (int f = 0; f < 2; f++)
                    fz.Expect(war2.Fs[f].Phase == war.Fs[f].Phase && Math.Abs(war2.Fs[f].Weariness - war.Fs[f].Weariness) < 1e-9 && war2.Fs[f].LostSeen == war.Fs[f].LostSeen,
                        $"the rhythm of faction {f} changed in a save: {war.Fs[f].Phase}/{war.Fs[f].Weariness:0.000} -> {war2.Fs[f].Phase}/{war2.Fs[f].Weariness:0.000}");
                fz.Count("saved");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------- siege.clock

    sealed class SiegeRel(int a, int b) : IRelations
    {
        public bool Hostile(int x, int y) => (x == a && y == b) || (x == b && y == a);
        public bool HostileToPlayer(int faction) => false;
    }

    /// <summary>
    /// F1 sieges on a small war with random besiegers, garrisons, patience and lifts: the phase only rises within one siege and is 0 with
    /// none; starving only after half the endurance, ready only after all of it; besiegers and defenders never hold fire once the place is
    /// ready; a home town is overrun only when ready; nobody marches on a place inside its hold time.
    /// </summary>
    static void SiegeClock(PzaFuzz fz)
    {
        var w = new World();
        w.Rng.State = (ulong)fz.Int(1, int.MaxValue);
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int sk = w.AddFaction("sk", "Shek", false, false);
        var kind = fz.Pick(new[] { PlaceKind.Base, PlaceKind.Resource, PlaceKind.Territory });
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, kind, 3, hn);
        int squin = w.AddPlace("squin", "Squin", new Vector2(30000, 0), PlaceKind.Base, 3, sk);
        int teeth = w.AddPlace("teeth", "Bad Teeth", new Vector2(-30000, 0), PlaceKind.Base, 3, hn);   // a second Holy town: it can pick Stack while Stack stands empty
        var war = new Warfare(new WarfareConfig { SeedGarrisons = false, Sieges = true, HoldHours = fz.Chance(0.5) ? fz.Int(1, 400) : 0,
            SiegeSupply = fz.Bool(), PlanDaysMin = fz.Bool() ? 1 : 0, PlanDaysMax = 2 });
        w.AddModule(war);
        w.StartNew();
        var rel = new SiegeRel(hn, sk);
        if (fz.Chance(0.7)) war.Ps[stack].NextDefense = 1e9;
        war.Ps[squin].NextTargets = fz.Chance(0.5) ? 1e9 : 0;                         // Squin's own war on Stack: on in half the cases
        for (int k = fz.Int(0, 3); k > 0; k--) w.SpawnBand(hn, stack, BandRole.Garrison, Vector2.Zero, "warfare");
        for (int k = fz.Int(0, 6); k > 0; k--) w.SpawnBand(sk, squin, BandRole.Garrison, w.Places[squin].Pos, "warfare");
        for (int k = fz.Int(2, 8); k > 0; k--) w.SpawnBand(hn, teeth, BandRole.Garrison, w.Places[teeth].Pos, "warfare");   // enough to muster a march

        int lastPhase = 0;
        double lastInvested = -1;
        for (int t = fz.Int(10, 800); t > 0; t--)
        {
            if (fz.Chance(0.02) && w.FindBand(w.SpawnBand(sk, squin, BandRole.Invader, new Vector2(900, 0), "warfare")) is { } nb)
            {
                nb.Leader[Axis.Patience] = (float)fz.Range(0, 1);
                (nb.Target, nb.TargetPos) = (stack, Vector2.Zero);
                war.OnArrive(w, nb, rel);
            }

            if (fz.Chance(0.003))                                                        // sieges must be able to outlast an endurance (3 to 15 days)
                foreach (var b in w.Bands.Where(b => b.Alive && b.State == BandState.Siege).ToList()) { w.Kill(b); fz.Count("lifted"); }

            if (fz.Chance(0.05))
            {
                double end0 = war.Ps[stack].Endurance, did = war.Feed(w, stack, fz.Range(-20000, 20000));
                if (did != 0) fz.Count(did > 0 ? "fed" : "boughtout");
                fz.Expect(Math.Abs(war.Ps[stack].Endurance - end0 - did) < 1e-6 && Math.Abs(war.Ps[stack].Fed) <= 240 + 1e-6, $"food: endurance {end0:0.0} -> {war.Ps[stack].Endurance:0.0} for {did:0.0} h, {war.Ps[stack].Fed:0.0} in all");
                if (did > 0) lastPhase = Math.Min(lastPhase, war.Ps[stack].Phase);            // the only thing that sets a siege back
            }

            if (fz.Chance(0.1) && w.Bands.Find(b => b.Alive && b.Role == BandRole.Traveller) is { } column) { w.Kill(column); fz.Count("columnlost"); }
            if (war.PlanForSale(w) != null && fz.Chance(0.1) && war.RevealPlan(w) is { Known: true }) fz.Count("revealed");
            long sent0 = war.Fired.ColumnsSent, in0 = war.Fired.ColumnsIn;
            long seq = w.Events.Count == 0 ? -1 : w.Events[^1].Seq, ready0 = war.Fired.ReadyToFall;
            double hold0 = war.Ps[stack].HoldUntil;
            int owner0 = w.Places[stack].Owner;
            for (int q = 0; q < 4; q++) w.Tick(0.25f, rel);

            fz.Count("columnsent", war.Fired.ColumnsSent - sent0);
            fz.Count("columnin", war.Fired.ColumnsIn - in0);
            fz.Expect(w.Bands.Count(b => b.Alive && b.Role == BandRole.Traveller && b.Target == stack && b.State == BandState.Moving) <= 1, "two supply columns for one siege");
            foreach (var p in war.OpenPlans(w)) fz.Expect(war.Ps[p.From].InvTarget == p.Target || w.Places[p.From].Owner != p.Faction, "a plan without its attack");
            var s = war.Ps[stack];
            fz.Expect(s.Phase is >= 0 and <= 3, $"phase {s.Phase}");
            bool besieged = w.Places[stack].Owner >= 0 && w.Bands.Any(b => b.Alive && b.State == BandState.Siege && b.Target == stack);
            if (!besieged && w.Places[stack].Owner == owner0) fz.Expect(s.Invested < 0 && s.Phase == 0, $"no siege, but its clock runs (since {s.Invested:0}, phase {s.Phase}; owner {w.Places[stack].Owner}; "
                + string.Join(", ", w.Bands.Where(b => b.Target == stack || b.State == BandState.Siege).Select(b => $"{b.Faction}:{b.State}:{b.Target}:{(b.Alive ? "alive" : "dead")}")) + ")");
            if (s.Invested >= 0)
            {
                double el = w.Now - s.Invested;
                if (s.Phase >= 2) fz.Expect(el >= s.Endurance / 2 - 1e-6, $"starving after {el:0.0} h of {s.Endurance:0.0}");
                if (s.Phase == 3) fz.Expect(el >= s.Endurance - 1e-6, $"ready after {el:0.0} h of {s.Endurance:0.0}");
                if (s.Invested == lastInvested) fz.Expect(s.Phase >= lastPhase, $"phase fell from {lastPhase} to {s.Phase} in one siege");
            }
            else fz.Expect(s.Phase == 0, $"phase {s.Phase} with no siege");
            if (s.Phase == 1 && lastPhase == 0) fz.Count("invested");
            if (s.Phase == 2 && lastPhase < 2) fz.Count("starving");
            if (s.Phase == 3 && lastPhase < 3) fz.Count("ready");

            foreach (var e in w.Events.Where(e => e.Seq > seq))
            {
                if (e.Key == "overrun" && e.Place == stack)
                {
                    fz.Count("overrun");
                    fz.Expect(lastPhase == 3 || war.Fired.ReadyToFall > ready0, $"overrun before the place was ready (phase {lastPhase})");
                }

                if (e.Type == EventType.Capture && e.Place == stack && e.A == sk && fz.Chance(0.7))
                {
                    war.Ps[teeth].Targets[0] = stack;                                    // a stale pick from before the capture (picked while empty)
                    fz.Count("stale");
                }

                if (e.Type == EventType.Invasion && e.Place == stack)
                    fz.Expect(hold0 <= e.Time, $"a march on Stack at {e.Time:0} inside its hold until {hold0:0}");   // the hold as it stood then
            }

            foreach (var a in w.Bands.Where(b => b.Alive && b.State == BandState.Siege && b.Target == stack).ToList())
                foreach (var d in w.Bands.Where(b => b.Alive && b.Faction == hn && w.Settled(b, stack)).ToList())
                    if (war.HoldsFire(w, a, d)) { fz.Count("heldfire"); fz.Expect(s.Phase < 3, "held fire at a place ready to fall"); }

            (lastPhase, lastInvested) = (s.Phase, s.Invested);
        }
    }

    // -------------------------------------------------------------------------------------------------------------------- outlaw.strike

    static readonly string[] OutlawRules = ["struck", "notnow", "unknown", "young", "cooling", "down", "away"];

    static long[] OutlawCounts(OutlawLink l) => [l.Struck, l.NotNow, l.Unknown, l.TooYoung, l.Cooling, l.Down, l.NotOwnGround];

    static Vector2 Spot(PzaFuzz fz, float r) => new((float)fz.Range(-r, r), (float)fz.Range(-r, r));

    static void OutlawStrike(PzaFuzz fz)
    {
        TwrStandIn.Reset(fz);
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false);
        int sk = w.AddFaction(Lore.Shek, "Shek", false, false);
        for (int i = fz.Int(1, 4); i > 0; i--) w.AddPlace("p" + i, "P" + i, Spot(fz, 20000), PlaceKind.Base, 3, fz.Bool() ? hn : sk);
        w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
        w.StartNew();
        for (int i = fz.Int(1, 5); i > 0; i--) w.SpawnBand(fz.Bool() ? hn : sk, 0, fz.Bool() ? BandRole.Patrol : BandRole.Invader, Spot(fz, 20000), "warfare");
        var link = new OutlawLink(() => typeof(TwrStandIn));
        var bossSince = new Dictionary<string, double>(StringComparer.Ordinal);
        var lastStrike = new Dictionary<string, double>(StringComparer.Ordinal);
        double now = fz.Range(0, 1000);
        for (int t = fz.Int(1, 400); t > 0; t--)
        {
            now += fz.Below(10) == 0 ? fz.Range(0, 24 * 40) : fz.Range(0, 3);
            TwrStandIn.Shuffle(fz, now, bossSince);
            foreach (var b in w.Bands) if (fz.Chance(0.2)) b.Pos = fz.Pick(TwrStandIn.Camps.Values.ToList()) + Spot(fz, 2000);
            long[] before = OutlawCounts(link);
            int calls = TwrStandIn.Calls.Count;
            link.Step(w, now);
            long[] after = OutlawCounts(link);
            for (int i = 0; i < OutlawRules.Length; i++) fz.Count(OutlawRules[i], after[i] - before[i]);
            foreach (var (name, took) in TwrStandIn.Calls.Skip(calls))
            {
                var row = TwrStandIn.Rows[name];
                fz.Expect(row["Known"] is true, $"{name} struck before the squad heard of them");
                fz.Expect(row["Status"] is "alive" or "succeeded" && row["Mood"] is not "wounded", $"{name} struck while {row["Status"]} / {row["Mood"]}");
                if (row.TryGetValue("StrikableAfter", out var sa) && sa is double grace)
                    fz.Expect(now >= grace, $"{name} struck at {now:0.#} before TWR's StrikableAfter {grace:0.#}");
                else
                    fz.Expect(now - bossSince[name] >= OutlawLink.GraceHours, $"{name} struck {now - bossSince[name]:0.#} h after its boss took over (a week: {OutlawLink.GraceHours})");
                if (!took) continue;
                fz.Expect(!lastStrike.TryGetValue(name, out double last) || now - last >= OutlawLink.CooldownHours, $"{name} struck twice in {now - last:0.#} h");
                lastStrike[name] = now;
            }
        }
    }

    /// <summary>A stand-in for TWR's outlaw surface (WastelandApi 4, and 5's StrikableAfter at random) whose outlaws the fuzz changes.</summary>
    static class TwrStandIn
    {
        public const int Version = 4;
        public static readonly Dictionary<string, Dictionary<string, object>> Rows = new(StringComparer.Ordinal);
        public static readonly Dictionary<string, Vector2> Camps = new(StringComparer.Ordinal);
        public static readonly List<(string Name, bool Took)> Calls = [];
        static PzaFuzz? s_fz;
        static bool s_api5;

        public static void Reset(PzaFuzz fz)
        {
            s_fz = fz;
            s_api5 = fz.Chance(0.3);
            Rows.Clear();
            Camps.Clear();
            Calls.Clear();
            for (int i = fz.Int(1, 4); i > 0; i--)
            {
                string n = "Outlaw " + i;
                Rows[n] = new() { ["Name"] = n, ["Status"] = "alive", ["Successor"] = "", ["Mood"] = "raiding", ["Known"] = fz.Chance(0.7) };
                Camps[n] = Spot(fz, 20000);
            }
        }

        public static void Shuffle(PzaFuzz fz, double now, Dictionary<string, double> bossSince)
        {
            string[] moods = ["raiding", "lying-low", "gathering", "wounded"], ends = ["alive", "dead", "jailed", "joined"];
            foreach (var (n, r) in Rows)
            {
                if (bossSince.TryAdd(n, now) && s_api5) r["StrikableAfter"] = now + OutlawLink.GraceHours;
                if (fz.Chance(0.05)) r["Known"] = true;
                if (fz.Chance(0.05)) r["Mood"] = fz.Pick(moods);
                if (fz.Chance(0.02)) r["Status"] = fz.Pick(ends);
                if (!fz.Chance(0.06)) continue;
                r["Status"] = "succeeded";                                                    // a new boss: a new week
                r["Successor"] = "Heir " + fz.Int(0, 99999);
                bossSince[n] = now;
                if (s_api5) r["StrikableAfter"] = now + OutlawLink.GraceHours;
            }
        }

        public static IReadOnlyList<IReadOnlyDictionary<string, object>> Outlaws() =>
            [.. Rows.Values.Select(r => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>(r))];

        public static string OutlawAt(float x, float z, float within) =>
            Camps.Where(c => Vector2.Distance(c.Value, new Vector2(x, z)) <= within).Select(c => c.Key).FirstOrDefault() ?? "";

        public static bool HideoutStruck(string name, string by, bool bloodied, string source)
        {
            bool took = !s_fz!.Chance(0.2);
            Calls.Add((name, took));
            return took;
        }
    }

    /// <summary>A string length of five 0xFF bytes at <paramref name="at"/> (BinaryReader throws FormatException on it).</summary>
    static byte[] BadLength(byte[] b, int at)
    {
        var c = (byte[])b.Clone();
        for (int i = at; i < Math.Min(at + 5, c.Length); i++) c[i] = 0xFF;
        return c;
    }

    static void OutlawRead(PzaFuzz fz)
    {
        using var ms = new MemoryStream();
        new OutlawLink(() => null).Write(ms);
        using var o = new MemoryStream();
        using (var bw = new BinaryWriter(o))
        {
            bw.Write(ms.ToArray()[..8]);                                                       // magic and version as the link writes them
            for (int part = 0; part < 3; part++)
            {
                bw.Write(2);
                bw.Write("Dolan Pike");
                bw.Write(fz.Range(0, 1000));
                bw.Write("Pyke Ludlow|Esme Ludlow");
                bw.Write(double.NaN);
            }
        }

        byte[] valid = o.ToArray();
        byte[] bytes = fz.Below(4) switch { 0 => valid, 1 => fz.Mutate(valid), 2 => BadLength(valid, 12), _ => valid[..fz.Int(0, valid.Length)] };
        try
        {
            int kept = new OutlawLink(() => null).Read(new MemoryStream(bytes));
            fz.Expect(kept >= 0, $"kept {kept}");
            if (ReferenceEquals(bytes, valid)) fz.Expect(kept == 3, $"the good section kept {kept}, not 3 (the NaN rows dropped)");
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            fz.Expect(false, $"OutlawLink.Read threw {e.GetType().Name}: {e.Message}");
        }
    }

    // ------------------------------------------------------------------------------------------------------------------ squads.handover

    sealed class Host(PzaFuzz fz, bool canGiveBack, bool holdStopsLoaded) : ISquadHost
    {
        public readonly Dictionary<int, (bool Dead, int Size, Vector2 Pos)> Squads = [];
        public readonly HashSet<int> LoadedNow = [], Held = [];
        public double RefuseSpawn, RefuseBack;
        int _next = 1000;

        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag)
        {
            if (fz.Chance(RefuseSpawn)) return -1;
            Squads[_next] = (false, fz.Int(1, 12), at);
            Held.Add(_next);
            return _next++;
        }

        public void Send(int squad, Vector2 goal) { }

        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => Squads.TryGetValue(squad, out var s) ? s : null;

        public IEnumerable<(int Squad, string Tag)> Tagged() => [];

        public bool CanGiveBack => canGiveBack;

        public bool GiveBack(int squad)
        {
            if (!canGiveBack || fz.Chance(RefuseBack) || !Squads.Remove(squad)) return false;
            LoadedNow.Remove(squad);
            Held.Remove(squad);
            return true;
        }

        public bool Loaded(int squad) => LoadedNow.Contains(squad);

        public bool HoldStopsLoaded => holdStopsLoaded;

        public void SetHeld(int squad, bool held)
        {
            if (held) Held.Add(squad);
            else Held.Remove(squad);
        }
    }

    static Vector2 Point(PzaFuzz fz) => new((float)fz.Range(-120000, 120000), (float)fz.Range(-120000, 120000));   // the game's positions are finite

    static void HandOver(PzaFuzz fz)
    {
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false);
        int sk = w.AddFaction(Lore.Shek, "Shek", false, false);
        var places = new List<int>();
        for (int i = fz.Int(2, 6); i > 0; i--) places.Add(w.AddPlace("p" + i, "Place " + i, Point(fz), PlaceKind.Base, 3, fz.Bool() ? hn : sk));
        w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
        w.StartNew();
        for (int i = fz.Int(1, 10); i > 0; i--)
        {
            var b = w.FindBand(w.SpawnBand(fz.Bool() ? hn : sk, fz.Int(1, 3), fz.Pick(new[] { BandRole.Invader, BandRole.Patrol, BandRole.Traveller }), Point(fz), "warfare"))!;
            w.Send(b, fz.Pick(places), b.Role);
        }

        var cfg = Lore.Squads();
        if (fz.Chance(0.3)) cfg.MaxSquads = fz.Int(0, 6);
        if (fz.Chance(0.3)) cfg.FarSyncs = fz.Int(1, 6);
        if (fz.Chance(0.3)) cfg.CooldownSyncs = fz.Int(0, 40);
        var squads = new Squads(cfg);
        var host = new Host(fz, fz.Chance(0.7), fz.Bool()) { RefuseSpawn = fz.Chance(0.3) ? 0.3 : 0, RefuseBack = fz.Chance(0.3) ? 0.4 : 0 };
        var backAt = new Dictionary<int, long>();
        var players = new List<Vector2> { Point(fz) };

        for (int t = fz.Int(1, 120); t > 0; t--)
        {
            // the world between syncs: the player moves, squads load, unload, walk, reach their goal or die
            if (fz.Chance(0.2)) players = fz.Below(6) == 0 ? [] : [.. Enumerable.Range(0, fz.Int(1, 3)).Select(_ => Point(fz))];
            foreach (int id in host.Squads.Keys.ToList())
            {
                var s = host.Squads[id];
                if (fz.Chance(0.15)) { if (!host.LoadedNow.Add(id)) host.LoadedNow.Remove(id); }
                if (fz.Chance(0.2)) s.Pos = fz.Chance(0.4) && squads.SquadOf.FirstOrDefault(e => e.Value == id) is { Value: > 0 } e && w.FindBand(e.Key) is { } bb
                    ? bb.TargetPos + new Vector2((float)fz.Range(-400, 400), (float)fz.Range(-400, 400))
                    : Point(fz);
                if (fz.Chance(0.02)) s = s with { Dead = true };
                if (fz.Chance(0.02)) s = s with { Size = 0 };
                host.Squads[id] = s;
                if (fz.Chance(0.01)) host.Squads.Remove(id);
            }

            if (fz.Chance(0.03) && w.Bands.Count > 0)                                   // a supply column that delivered: gone, no loss
            {
                var done = fz.Pick(w.Bands);
                w.Disband(done);
                w.Bands.Remove(done);
            }

            long done0 = squads.Dismissed;
            long handed = squads.HandedOver, lost = squads.LostWithSquad, far = squads.GivenBackFar, goal = squads.GivenBackAtGoal,
                refused = squads.GiveBackRefused, loose = squads.ReleasedLoaded, again = squads.HeldAgain;
            var before = squads.SquadOf.Keys.ToHashSet();
            squads.Sync(w, host, players);

            fz.Count("handed", squads.HandedOver - handed);
            fz.Count("lost", squads.LostWithSquad - lost);
            fz.Count("done", squads.Dismissed - done0);
            fz.Count("back.far", squads.GivenBackFar - far);
            fz.Count("back.goal", squads.GivenBackAtGoal - goal);
            fz.Count("back.refused", squads.GiveBackRefused - refused);
            fz.Count("loose", squads.ReleasedLoaded - loose);
            fz.Count("held.again", squads.HeldAgain - again);

            fz.Expect(squads.SquadOf.Count <= Math.Max(cfg.MaxSquads, 0), $"{squads.SquadOf.Count} squads over the cap of {cfg.MaxSquads}");
            foreach (var (bandId, squad) in squads.SquadOf)
            {
                var b = w.FindBand(bandId);
                fz.Expect(b is { Alive: true, External: true }, $"squad {squad}'s band {bandId} is {(b == null ? "gone" : $"alive {b.Alive}, external {b.External}")}");
                if (host.HoldStopsLoaded)
                {
                    if (!before.Contains(bandId)) continue;                      // handed over this sync: not yet followed
                    bool loaded = host.LoadedNow.Contains(squad), held = host.Held.Contains(squad);
                    fz.Expect(loaded != held, $"API 2: squad {squad} {(loaded ? "loaded and still held" : "a stand-in and left loose")}");
                }
                else fz.Expect(host.Held.Contains(squad), $"API 3: squad {squad}'s hold was taken off");
            }

            foreach (var b in w.Bands.Where(x => x.Alive && x.External))
                fz.Expect(squads.SquadOf.ContainsKey(b.Id), $"external band {b.Id} has no squad");
            foreach (int bandId in before.Where(id => !squads.SquadOf.ContainsKey(id)))
                if (w.FindBand(bandId) is { Alive: true } b)
                {
                    fz.Expect(!b.External, $"band {bandId} left the game but is still external");
                    backAt[bandId] = squads.Syncs;
                }

            foreach (var (bandId, at) in backAt)
            {
                if (!squads.SquadOf.ContainsKey(bandId) || before.Contains(bandId)) continue;
                fz.Expect(squads.Syncs - at > cfg.CooldownSyncs, $"band {bandId} handed over again {squads.Syncs - at} syncs after it was given back (cool-down {cfg.CooldownSyncs})");
            }
            foreach (var (bandId, at) in backAt)
                if (!squads.SquadOf.ContainsKey(bandId) && squads.Syncs - at <= cfg.CooldownSyncs && cfg.CooldownSyncs > 0) fz.Count("cooldown.kept");

            if (!host.CanGiveBack) fz.Expect(squads.GivenBackFar + squads.GivenBackAtGoal == 0, "a squad given back where the game can't take one");
            if (!host.HoldStopsLoaded) fz.Expect(squads.ReleasedLoaded == 0, "API 3: a hold released");
            fz.Expect(squads.HandedOver == squads.SquadOf.Count + squads.LostWithSquad + squads.GivenBackFar + squads.GivenBackAtGoal + squads.Dismissed,
                $"handed over {squads.HandedOver} != in the game {squads.SquadOf.Count} + lost {squads.LostWithSquad} + given back {squads.GivenBackFar + squads.GivenBackAtGoal}");
        }
    }

    // ------------------------------------------------------------------------------------------------------------------------ save.read

    sealed class Relations(params (int A, int B)[] hostile) : IRelations
    {
        public bool Hostile(int x, int y) => hostile.Any(h => (h.A == x && h.B == y) || (h.A == y && h.B == x));
        public bool HostileToPlayer(int faction) => false;
    }

    static readonly Relations Rel = new((0, 1), (0, 2), (1, 2), (3, 0), (3, 1), (4, 0), (4, 1), (4, 2));

    static World Build(ulong seed)
    {
        var w = new World();
        w.Rng.State = seed;
        w.AddFaction("hn", "Holy Nation", false, false);
        w.AddFaction("sk", "Shek", false, false);
        w.AddFaction("st", "Slave Traders", false, true);
        w.AddFaction("db", "Dust Bandits", false, false);
        w.AddFaction("beak", "Beak Things", true, false);
        (string Key, float X, float Z, PlaceKind Kind, int Res, int Owner)[] places =
        [
            ("stack", 0, 0, PlaceKind.Base, 3, 0), ("farm", 20000, 5000, PlaceKind.Resource, 2, 0), ("squin", 60000, 0, PlaceKind.Base, 3, 1),
            ("ruins", 40000, 15000, PlaceKind.Territory, 2, 1), ("slave", 30000, -30000, PlaceKind.Resource, 2, 2),
            ("camp", 30000, 30000, PlaceKind.Territory, 1, 3), ("nest", 10000, 40000, PlaceKind.Lair, 0, 4), ("tower", 50000, -15000, PlaceKind.Territory, 1, -1),
        ];
        foreach (var p in places) w.AddPlace(p.Key, p.Key, new Vector2(p.X, p.Z), p.Kind, p.Res, p.Owner);
        w.Roads = new Roads();
        for (int i = 0; i < w.Places.Count; i++)
            for (int k = i + 1; k < w.Places.Count; k++)
                if (Vector2.Distance(w.Places[i].Pos, w.Places[k].Pos) < 40000)
                    w.Roads.Add(i, k, Vector2.Distance(w.Places[i].Pos, w.Places[k].Pos) * 1.2f);
        w.AddModule(new Economy(new EconomyConfig { CutRoads = true, Profiles = [new EconomyProfile { Faction = "st", PoolOf = "sk" }] }));
        w.AddModule(new Slavery());
        w.AddModule(new Fauna());
        w.AddModule(new Warfare(new WarfareConfig { UseEconomy = true, ClaimsHold = true, MusterPatienceHours = 24, Motives = new MotiveConfig(), Sieges = true,
            PlanDaysMin = 1, PlanDaysMax = 3, SiegeSupply = true }));
        return w;
    }

    static byte[] SaveOf(World w)
    {
        using var ms = new MemoryStream();
        WorldSave.Write(w, ms);
        return ms.ToArray();
    }

    static string State(World w) =>
        string.Join('\n', new[] { $"{w.Now} {w.Rng.State} {w.NameRng.State}" }
            .Concat(w.Places.Select(p => $"{p.Key}:{p.Owner}"))
            .Concat(w.Bands.Select(b => $"{b.Id} {b.Faction} {b.Size} {b.State} {b.Pos.X} {b.Pos.Y}")));

    static readonly List<byte[]> Saves = [];

    static void SaveRead(PzaFuzz fz)
    {
        if (Saves.Count < 3)
        {
            var w = Build((ulong)(Saves.Count + 1));
            w.StartNew();
            for (int h = 1; h <= (Saves.Count + 1) * 6 * 24; h++) w.Advance(h, Rel);
            Saves.Add(SaveOf(w));
        }

        byte[] good = fz.Pick(Saves);
        bool damage = !fz.Chance(0.05);
        byte[] bytes = !damage ? good : fz.Below(3) == 0 ? good[..fz.Int(0, good.Length - 1)] : fz.Mutate(good);   // a third cut off short
        var target = Build(99);
        string before = State(target);
        try
        {
            WorldSave.Read(target, new MemoryStream(bytes));
            fz.Count("loaded");
        }
        catch (InvalidDataException)
        {
            fz.Count("refused");
            fz.Expect(damage, "an undamaged save was refused");
            fz.Expect(State(target) == before, "a refused save changed the world");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            fz.Expect(false, $"WorldSave.Read threw {e.GetType().Name}: {e.Message}");
        }
    }

    // ------------------------------------------------------------------------------------------------------------------------- twr.read

    static World? s_twrWorld;
    static byte[]? s_twrGood;

    static byte[]? s_outlawGood;

    /// <summary>A good outlaw section: the link's header, then one finite time in each of its three parts.</summary>
    static byte[] OutlawGood()
    {
        if (s_outlawGood != null) return s_outlawGood;
        using var ms = new MemoryStream();
        new OutlawLink(() => null).Write(ms);
        using var o = new MemoryStream();
        using (var bw = new BinaryWriter(o))
        {
            bw.Write(ms.ToArray()[..8]);
            for (int part = 0; part < 3; part++)
            {
                bw.Write(1);
                bw.Write("Dolan Pike");
                bw.Write(500.0);
            }
        }

        return s_outlawGood = o.ToArray();
    }

    static void LinkRead(PzaFuzz fz)
    {
        TwrRead(fz);                                                     // builds s_twrWorld and s_twrGood (and fuzzes the overrun reader once more)
        var w = s_twrWorld!;
        byte[] twrGood = s_twrGood!, outlawGood = OutlawGood();
        byte[] Damage(byte[] b) => fz.Below(3) switch { 0 => fz.Mutate(b), 1 => b[..fz.Int(0, b.Length)], _ => BadLength(b, 8 + fz.Int(0, 4)) };

        int which = fz.Below(3);                                         // 0: both good, 1: the overrun section damaged, 2: the outlaw section damaged
        byte[] twr = which == 1 ? Damage(twrGood) : twrGood, outlaw = which == 2 ? Damage(outlawGood) : outlawGood;
        bool twrIntact = twr.AsSpan().SequenceEqual(twrGood), outlawIntact = outlaw.AsSpan().SequenceEqual(outlawGood);

        var (twrLink, outlawLink) = (new WastelandLink(() => null), new OutlawLink(() => null));
        LinkSave.Read(new MemoryStream([.. twrGood, .. outlawGood]), w, twrLink, outlawLink);  // the links hold an earlier load
        try
        {
            var r = LinkSave.Read(new MemoryStream([.. twr, .. outlaw]), w, twrLink, outlawLink);
            fz.Expect(r.Overruns == twrLink.Pending, $"reported {r.Overruns} overruns, the link holds {twrLink.Pending}");
            fz.Expect(r.OutlawTimes == outlawLink.Times, $"reported {r.OutlawTimes} outlaw times, the link holds {outlawLink.Times}");
            if (r.Damage?.StartsWith("the save's waiting overruns", StringComparison.Ordinal) == true)
                fz.Expect(twrLink.Pending == 0 && outlawLink.Times == 0, $"a damaged overrun section kept {twrLink.Pending} overruns and {outlawLink.Times} times");
            if (twrIntact && outlawIntact) fz.Expect(r == new LinkSave.Result(2, 3, null), $"two good sections gave {r}");
            if (twrIntact && !outlawIntact && r.Damage != null)
                fz.Expect(r.Overruns == 2 && twrLink.Pending == 2, $"a damaged outlaw section lost the overruns ({r.Overruns}, holding {twrLink.Pending})");
            fz.Count(which == 0 ? "clean" : which == 1 ? "twr.damaged" : "outlaw.damaged");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            fz.Expect(false, $"LinkSave.Read threw {e.GetType().Name}: {e.Message} (the load would turn Dustlife off for the world)");
        }
    }

    static void TwrRead(PzaFuzz fz)
    {
        var w = s_twrWorld ??= Build(5);
        if (s_twrGood == null)
        {
            using var ms = new MemoryStream();
            new WastelandLink(() => null).Write(ms, w);
            byte[] head = ms.ToArray()[..8];                          // magic and version as the link writes them
            using var o = new MemoryStream();
            using (var bw = new BinaryWriter(o))
            {
                bw.Write(head);
                bw.Write(3);
                foreach (var (p, f, hrs) in new[] { ("stack", "sk", 10.0), ("ruins", "", 2.5), ("gone", "hn", 1.0) }) { bw.Write(p); bw.Write(f); bw.Write(hrs); }
            }
            s_twrGood = o.ToArray();
        }

        byte[] bytes = fz.Below(5) switch { 0 => s_twrGood, 1 => fz.Mutate(s_twrGood), 2 => s_twrGood[..fz.Int(0, s_twrGood.Length)], 3 => BadLength(s_twrGood, 12), _ => fz.Mutate(new byte[fz.Int(0, 64)]) };
        var link = new WastelandLink(() => null);
        try
        {
            int kept = link.Read(new MemoryStream(bytes), w);
            fz.Expect(kept >= 0 && kept <= w.Places.Count && kept == link.Pending, $"kept {kept}, pending {link.Pending}");
            fz.Count("kept", kept);
            if (ReferenceEquals(bytes, s_twrGood)) fz.Expect(kept == 2, $"the good section kept {kept}, not 2");
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            fz.Expect(false, $"WastelandLink.Read threw {e.GetType().Name}: {e.Message} (DustlifeSystem.ReadLink doesn't catch it)");
        }
    }
}
