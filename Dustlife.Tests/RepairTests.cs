// Dustlife (A-Life for Kenshi) for Meitou: the repairs of 2026-12-28 (mod tie-together review). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

public class RepairTests
{
    sealed class Peace : IRelations
    {
        public bool Hostile(int a, int b) => false;
        public bool HostileToPlayer(int faction) => false;
    }

    sealed class Enemies : IRelations
    {
        public bool Hostile(int a, int b) => a != b;
        public bool HostileToPlayer(int faction) => false;
    }

    /// <summary>Supply Lines as Dustlife sees it: stock by node id and good.</summary>
    sealed class Stores : IEconomySource
    {
        public readonly Dictionary<(string, string), double> Stock0 = [];
        public bool Active => true;
        public double Food = -1;                                                     // days of food at any place asked; -1: unknown
        public double FoodDays(string node) => Food;
        public double Stock(string node, string good) => Stock0.GetValueOrDefault((node, good));
        public bool TryConsume(string node, string good, double amount, string reason)
        {
            if (Stock0.GetValueOrDefault((node, good)) + 1e-6 < amount) return false;
            Stock0[(node, good)] -= amount;
            return true;
        }
    }

    [Fact]
    public void A_raise_is_paid_across_the_blocs_towns_when_the_home_alone_cannot_pay()
    {
        var stores = new Stores();
        var eco = new Economy(new EconomyConfig()) { External = stores };
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false);
        int home = w.AddPlace("home", "Poor Outpost", Vector2.Zero, PlaceKind.Base, 10, hn);
        w.AddPlace("rich", "Rich Town", new Vector2(5000, 0), PlaceKind.Base, 10, hn);
        w.AddModule(eco);
        w.StartNew();
        const int men = 6;
        float arms = men * eco.Cfg.ArmsPerMan, food = men * eco.Cfg.FoodPerMan;
        stores.Stock0[("home", "arms")] = arms / 3;                                 // the home has a third of the arms and no food
        stores.Stock0[("rich", "arms")] = 1000;
        stores.Stock0[("rich", "food")] = 1000;
        eco.Tick(w, 1, new Peace());
        Assert.True(eco.CanRaise(w, hn, men));

        eco.PayRaise(w, hn, men, home);
        Assert.Equal(0, stores.Stock0[("home", "arms")], 3);                        // the home gave what it had
        Assert.Equal(1000 - arms * 2 / 3, stores.Stock0[("rich", "arms")], 2);      // the rest came from the other town
        Assert.Equal(1000 - food, stores.Stock0[("rich", "food")], 2);
        Assert.Equal(1, eco.ExternalRaises);
        Assert.Equal(0, eco.ExternalShort);                                         // before the repair nothing was taken and the band was free

        stores.Stock0[("rich", "arms")] = arms / 2;                                 // now nobody can pay in full: counted, not hidden
        stores.Stock0[("rich", "food")] = 0;
        eco.PayRaise(w, hn, men, home);
        Assert.Equal(1, eco.ExternalShort);
        Assert.Equal(arms / 2, eco.ExternalShortArms, 2);
        Assert.Equal(food, eco.ExternalShortFood, 2);
    }

    static (World W, Warfare War, Stores Stores, int Stack, Action<double> Days) FoodSiege(double food)
    {
        var stores = new Stores { Food = food };
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false), sk = w.AddFaction(Lore.Shek, "Shek Kingdom", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        int squin = w.AddPlace("squin", "Squin", new Vector2(60000, 0), PlaceKind.Base, 3, sk);
        w.AddModule(new Economy(new EconomyConfig()) { External = stores });
        var war = new Warfare(new WarfareConfig { Sieges = true, UseEconomy = true, SeedGarrisons = false, ExpansionAggression = 0 });
        w.AddModule(war);
        w.StartNew();
        w.SpawnBand(hn, stack, BandRole.Garrison, Vector2.Zero, "warfare");
        var b = w.FindBand(w.SpawnBand(sk, squin, BandRole.Invader, new Vector2(1000, 0), "warfare"))!;
        (b.Target, b.TargetPos, b.State, b.StayUntil) = (stack, Vector2.Zero, BandState.Siege, 1e9);
        var rel = new Enemies();
        double h = 0;
        return (w, war, stores, stack, d => { for (double end = h + d * 24; h < end;) w.Advance(h += 1, rel); });
    }

    [Fact]
    public void With_supply_lines_food_a_besieged_town_starves_and_falls_by_its_real_food_and_by_the_clock_without()
    {
        var (_, war, stores, stack, days) = FoodSiege(10);
        days(8);                                                                    // by the clock Stack would starve at day 5.4 (half of 10.8)
        Assert.Equal(1, war.Ps[stack].Phase);                                       // ten days of food: not starving
        stores.Food = 2;
        days(0.2);
        Assert.Equal(2, war.Ps[stack].Phase);                                       // under three days: starving
        stores.Food = 0;
        days(0.5);
        Assert.Equal(2, war.Ps[stack].Phase);                                       // none left, but not for a day yet
        Assert.Equal(0, war.Fired.ReadyToFall);
        days(0.8);
        Assert.Equal(1, war.Fired.ReadyToFall);                                     // a day without food: ready to fall (it may fall in the same hour)
        Assert.True(war.Fired.FoodClock > 0);

        var (_, clock, _, stack2, days2) = FoodSiege(-1);                           // Supply Lines has no number: Dustlife's own clock
        days2(5);
        Assert.Equal(1, clock.Ps[stack2].Phase);
        days2(1.2);
        Assert.Equal(2, clock.Ps[stack2].Phase);                                    // half its endurance by the clock
        Assert.Equal(0, clock.Fired.FoodClock);
    }

    static class ComposerV2
    {
        public const int Version = 2;
        public static bool Active => true;
        public static readonly List<string> Places = [];
        public static int OldCalls;
        public static IReadOnlyDictionary<string, object> Propose(string source, string id, string kind, string arc, double intensity, bool hostile,
            double earliest, double latest, double durationHours, double closeness, int ties, string reason, double now)
        {
            OldCalls++;
            return new Dictionary<string, object> { ["Answer"] = "go" };
        }

        public static IReadOnlyDictionary<string, object> ProposeAt(string source, string id, string kind, string arc, double intensity, bool hostile,
            double earliest, double latest, double durationHours, double closeness, int ties, string reason, string place, double now)
        {
            Places.Add(place);
            return new Dictionary<string, object> { ["Answer"] = "go" };
        }

        public static bool Ended(string source, string id, double now) => true;
    }

    [Fact]
    public void A_beat_goes_to_composer_2_with_its_town_as_a_node_id()
    {
        ComposerV2.Places.Clear();
        ComposerV2.OldCalls = 0;
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false), sk = w.AddFaction(Lore.Shek, "Shek Kingdom", false, false);
        int stack = w.AddPlace("7-Newwworld-INGAME", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        w.StartNew();
        w.Emit(EventType.SiegeBegan, sk, hn, stack, Vector2.Zero, 2, "siege_begin", "Shek Kingdom", "Stack", "The Holy Nation");
        var link = new ComposerLink(() => typeof(ComposerV2));
        link.Forward(w, [.. w.Events]);
        Assert.Equal(["town:7-Newwworld-INGAME"], ComposerV2.Places);
        Assert.Equal(0, ComposerV2.OldCalls);
        Assert.Equal((1, 1, 1), (link.Proposed, link.WithPlace, link.Go));
    }

    [Fact]
    public void Without_chronicle_the_assemblies_are_looked_through_once_and_then_every_ten_seconds()
    {
        long now = 1000;
        int scans = 0;
        var link = new ChronicleLink(() => now, () => { scans++; return []; });
        var w = new World();
        w.StartNew();
        for (int i = 0; i < 500; i++) link.Sync(w);
        Assert.Equal(1, scans);                                                     // before the repair: 500
        now += ChronicleLink.RetryMs - 1;
        link.Sync(w);
        Assert.Equal(1, scans);
        now += 1;
        link.Sync(w);
        Assert.Equal(2, scans);
        Assert.Equal(2, link.Probes);
        Assert.False(link.Bound);
    }
}

public class DeadRuinTests
{
    sealed class AtWar : IRelations
    {
        public bool Hostile(int a, int b) => a != b;
        public bool HostileToPlayer(int faction) => false;
    }

    /// <summary>A faction with no lore rules, a library in reach and nothing else.</summary>
    static (World W, Warfare War, Place Library) Map(bool ruin)
    {
        var w = new World();
        w.Rng.State = 5;
        int bs = w.AddFaction("bloodstamp", "Bloodstamp", false, false), se = w.AddFaction("empire", "Second Empire", false, false);
        w.AddPlace("scratch", "Scratch", Vector2.Zero, PlaceKind.Base, 3, bs);
        int lib = w.AddPlace("lib", "Lost Library", new Vector2(15000, 0), PlaceKind.Territory, 1, se);
        w.Places[lib].Ruin = ruin;
        var war = new Warfare(new WarfareConfig { SeedGarrisons = false, ExpansionAggression = 5 });
        w.AddModule(war);
        w.StartNew();
        return (w, war, w.Places[lib]);
    }

    [Fact]
    public void Nobody_goes_to_war_over_a_dead_ruin()
    {
        foreach (bool ruin in new[] { false, true })
        {
            var (w, war, lib) = Map(ruin);
            bool wanted = false;
            for (int h = 1; h <= 240; h++)
            {
                w.Advance(h, new AtWar());
                wanted |= war.Ps[0].Targets.Contains(lib.Id) || w.Bands.Any(b => b.Alive && b.Role == BandRole.Invader && b.Target == lib.Id);
            }

            Assert.Equal(!ruin, wanted);
        }
    }

    [Fact]
    public void A_siege_of_one_from_an_older_save_goes_home()
    {
        var (w, war, lib) = Map(ruin: true);
        var b = w.FindBand(w.SpawnBand(0, 0, BandRole.Invader, lib.Pos + new Vector2(1000, 0), "warfare"))!;
        (b.Target, b.TargetPos, b.State, b.StayUntil) = (lib.Id, lib.Pos, BandState.Siege, 1e9);
        war.Ps[0].Targets[0] = lib.Id;
        w.Advance(1, new AtWar());                                               // the first step only sets the clock
        w.Advance(2, new AtWar());
        Assert.NotEqual(BandState.Siege, b.State);
        Assert.NotEqual(lib.Id, b.Target);
        Assert.DoesNotContain(lib.Id, war.Ps[0].Targets);
        Assert.Equal(1, war.Fired.RuinsLeft);
    }
}

public class FeedersFirstTests
{
    sealed class AtWar : IRelations
    {
        public bool Hostile(int a, int b) => a != b;
        public bool HostileToPlayer(int faction) => false;
    }

    static (World W, Warfare War, int Sk, int Hn) Map(bool feedersFirst, bool onlyStack = false, bool order = true, float expand = 0)
    {
        var w = new World();
        w.Rng.State = 11;
        int sk = w.AddFaction(Lore.Shek, "Shek Kingdom", false, false), hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false);
        w.AddPlace("squin", "Squin", new Vector2(0, 0), PlaceKind.Base, 3, sk);
        w.AddPlace("stack", "Stack", new Vector2(40000, 0), PlaceKind.Base, 3, hn);
        w.AddPlace("mine", "Holy Mines", new Vector2(30000, 5000), PlaceKind.Resource, 2, hn);      // the two nearest to Stack feed it
        w.AddPlace("farm", "Holy Farm", new Vector2(45000, 8000), PlaceKind.Resource, 2, hn);
        w.AddPlace("far", "Far Farm", new Vector2(40000, 28000), PlaceKind.Resource, 2, hn);        // in range, but the third nearest
        var war = new Warfare(new WarfareConfig
        {
            FeedersFirst = feedersFirst, ExpansionAggression = expand, SeedGarrisons = false,
            Doctrines = [new Doctrine { Faction = Lore.Shek, Enemies = [Lore.HolyNation], Order = order ? ["Stack"] : [], OnlyPlaces = onlyStack ? ["Stack"] : [], Never = ["Far Farm"] }],
        });
        w.AddModule(war);
        w.StartNew();
        return (w, war, sk, hn);
    }

    static string First(World w, Warfare war) => war.Ps[0].Targets[0] is >= 0 and var t ? w.Places[t].Name : "";

    [Fact]
    public void The_farms_and_mines_that_feed_a_town_come_before_the_town()
    {
        var rel = new AtWar();
        var (w, war, sk, _) = Map(feedersFirst: true);
        for (int h = 1; h <= 12; h++) w.Advance(h, rel);
        Assert.Equal("Holy Mines", First(w, war));                                  // of Stack's two feeders, the nearer to Squin
        Assert.True(war.Fired.FeedersFirst > 0);

        w.Places[w.FindPlace("mine")].Owner = sk;                                   // the Shek hold one: they eat there, Stack does not
        w.SpawnBand(sk, w.FindPlace("mine"), BandRole.Garrison, w.Places[w.FindPlace("mine")].Pos, "warfare");
        for (int h = 13; h <= 30; h++) w.Advance(h, rel);
        Assert.Equal("Stack", First(w, war));

        var (w2, war2, _, _) = Map(feedersFirst: true);                             // twenty days of trying, no feeder taken: the town anyway
        for (int h = 1; h <= 24 * 21 + 12; h++) w2.Advance(h, rel);
        Assert.Equal("Stack", First(w2, war2));

        var (w3, war3, _, _) = Map(feedersFirst: false);                            // off: straight at the town, as before
        for (int h = 1; h <= 12; h++) w3.Advance(h, rel);
        Assert.Equal("Stack", First(w3, war3));
    }

    [Fact]
    public void The_rule_holds_for_a_faction_that_invades_only_one_town_and_for_a_target_chosen_by_score()
    {
        var rel = new AtWar();
        var (w, war, _, _) = Map(feedersFirst: true, onlyStack: true);              // as the United Cities with Okran's Shield
        for (int h = 1; h <= 12; h++) w.Advance(h, rel);
        Assert.Equal("Holy Mines", First(w, war));                                  // what supplies its one town comes first

        var (w2, war2, _, _) = Map(feedersFirst: true, order: false, expand: 1);    // no order: the scored choice, as the Holy Nation's
        for (int h = 1; h <= 48; h++) w2.Advance(h, rel);
        var targets = war2.Ps[0].Targets.Where(t => t >= 0).Select(t => w2.Places[t].Name).ToList();
        Assert.NotEmpty(targets);
        Assert.DoesNotContain("Stack", targets);                                    // a town in the list gave way to a feeder
        Assert.DoesNotContain("Far Farm", targets);                                 // "never" still holds
    }
}
