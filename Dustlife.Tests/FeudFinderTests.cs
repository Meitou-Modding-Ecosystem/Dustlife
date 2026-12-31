// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Simulation.Population;
using Xunit;

namespace Dustlife.Tests;

[Collection("game data")]
public class FeudFinderTests
{
    /// <summary>A big faction, three minors of which two are named enemies near each other, a modded pair far away, and a peaceful one.</summary>
    static (World W, Func<int, int, bool> Named, FeudFinder.Options O) Map()
    {
        var w = new World();
        int big = w.AddFaction("big", "Big Empire", false, false);
        int a = w.AddFaction("a-mod.mod", "Ash Riders", false, false), b = w.AddFaction("b-mod.mod", "Bone Eaters", false, false);
        int c = w.AddFaction("c", "Calm Folk", false, false), d = w.AddFaction("d", "Drifters", false, false), e = w.AddFaction("e", "Far Enemies", false, false);
        w.AddPlace("cap", "Capital", new Vector2(0, 0), PlaceKind.Base, 3, big);
        w.AddPlace("farm", "Big Farm", new Vector2(10000, 0), PlaceKind.Resource, 2, big);
        w.AddPlace("a1", "Ash Hold", new Vector2(100000, 0), PlaceKind.Base, 2, a);
        w.AddPlace("a2", "Camp", new Vector2(110000, 0), PlaceKind.Territory, 1, a);
        w.AddPlace("b1", "Bone Pit", new Vector2(125000, 0), PlaceKind.Resource, 2, b);
        w.AddPlace("b2", "Camp", new Vector2(118000, 5000), PlaceKind.Territory, 1, b);
        w.AddPlace("c1", "Calm Town", new Vector2(112000, -8000), PlaceKind.Base, 2, c);
        w.AddPlace("d1", "Drift Camp", new Vector2(20000, 15000), PlaceKind.Territory, 1, d);
        w.AddPlace("e1", "Far Fort", new Vector2(-200000, 0), PlaceKind.Base, 2, e);
        var named = new HashSet<(int, int)> { (a, b), (b, a), (d, big), (e, a), (big, c) };
        return (w, (x, y) => named.Contains((x, y)), new FeudFinder.Options { Majors = ["big"] });
    }

    [Fact]
    public void Named_enemies_in_reach_feud_and_a_minor_raids_the_big_faction_it_names()
    {
        var (w, named, o) = Map();
        var plan = FeudFinder.Find(w, named, o);
        var t = Assert.Single(plan.Theatres);                                       // the far enemies are out of reach, the calm folk name nobody
        Assert.Equal(["a-mod.mod", "b-mod.mod"], t.Factions);
        Assert.Equal(["Ash Hold", "Bone Pit"], t.Homes);                            // a town, then a farm; never the shared name "Camp"
        Assert.All(new[] { "a1", "a2", "b1", "b2" }, k => Assert.True(t.Holds(w.Places[w.FindPlace(k)].Pos)));
        Assert.False(t.Holds(w.Places[w.FindPlace("cap")].Pos));
        Assert.StartsWith("feud.", t.Name);
        var r = Assert.Single(plan.Raids);
        Assert.Equal(("d", "big"), (r.Faction, Assert.Single(r.Enemies)));          // the drifters name the empire; the empire naming the calm folk is no raid
        Assert.True(r.NoBases);                                                     // a farm is in reach: never the capital
        Assert.Equal(plan.Theatres.Select(x => x.Name), FeudFinder.Find(w, named, o).Theatres.Select(x => x.Name));   // the same data, the same names
    }

    [Fact]
    public void Skipped_factions_left_out_circles_and_fauna_take_no_part()
    {
        var (w, named, o) = Map();
        o.Skip = ["d"];
        o.LeaveOut = [(new Vector2(125000, 0), 4000)];                              // the Bone Pit lies in another war's ground
        var plan = FeudFinder.Find(w, named, o);
        Assert.Empty(plan.Raids);
        var t = Assert.Single(plan.Theatres);
        Assert.DoesNotContain("Bone Pit", t.Homes);
        w.Factions[w.FindFaction("b-mod.mod")].Fauna = true;
        Assert.Empty(FeudFinder.Find(w, named, o).Theatres);
    }

    [Fact]
    public void On_the_base_game_the_rule_finds_the_hand_listed_wars_and_raiders()
    {
        var install = GameInstall.Locate();
        Assert.SkipWhen(install is null, "no Kenshi install");
        var order = LoadOrder.BaseGame(install!);
        var data = PopulationData.Create(GameDatabase.Load(order), WorldLevelData.Load(install!, order, true).Towns());
        var w = GameSource.Build(data, new DustlifeSettings { MinorWars = true, Raids = true, DataFeuds = true }).War;
        var feuds = FeudState.Of(w)!;
        Assert.True(feuds.FromData);
        Assert.Equal(2, feuds.Theatres.Count);
        Assert.Contains(feuds.Theatres, t => t.Factions.Order().SequenceEqual(MinorTheatres.SouthEast.Factions.Order()) && t.Homes.Order().SequenceEqual(MinorTheatres.SouthEast.Homes.Order()));
        Assert.Contains(feuds.Theatres, t => t.Factions.Order().SequenceEqual(MinorTheatres.CannibalNorth.Factions.Order()));
        var rules = Modules.Raids.Of(w)!.Cfg.Rules;
        Assert.Equal(new[] { RaidRules.Berserkers, RaidRules.FlotsamNinjas, RaidRules.BandOfBones }.Order(), rules.Select(r => r.Faction).Order());
        Assert.Contains("Rebirth", rules.Single(r => r.Faction == RaidRules.FlotsamNinjas).FreesAt);
        Assert.All(feuds.Theatres, t => Assert.NotNull(w.GetModule(t.Name)));

        var fixedList = GameSource.Build(data, new DustlifeSettings { MinorWars = true, Raids = true }).War;
        Assert.False(FeudState.Of(fixedList)!.FromData);                            // off by default: the hand-made lists
        Assert.Equal(MinorTheatres.All.Select(t => t.Name), FeudState.TheatresOf(fixedList).Select(t => t.Name));
        Assert.False(new DustlifeSettings().DataFeuds);
    }

    [Fact]
    public void A_faction_with_no_squad_that_leaves_home_stays_out_and_the_log_says_so()
    {
        var (w, named, o) = Map();
        o.CanField = k => k != "d" && k != "b-mod.mod";
        var plan = FeudFinder.Find(w, named, o);
        Assert.Empty(plan.Raids);                                                   // the drifters hate the empire from home
        Assert.Empty(plan.Theatres);                                                // and a feud needs two who can march
        Assert.Contains(plan.Notes, n => n.Contains("stays home: Drifters"));
        Assert.Contains(plan.Notes, n => n.Contains("stays home: Bone Eaters"));
    }

    [Fact]
    public void Another_mod_can_let_mongrel_raid_or_put_it_in_the_main_war_and_reset_takes_it_back()
    {
        var install = GameInstall.Locate();
        Assert.SkipWhen(install is null, "no Kenshi install");
        var order = LoadOrder.BaseGame(install!);
        var data = PopulationData.Create(GameDatabase.Load(order), WorldLevelData.Load(install!, order, true).Towns());
        var on = new DustlifeSettings { MinorWars = true, Raids = true, DataFeuds = true };
        try
        {
            DustlifeRules.Reset();
            var plain = GameSource.Build(data, on).War;
            Assert.DoesNotContain(Modules.Raids.Of(plain)!.Cfg.Rules, r => r.Faction == FeudFinder.Mongrel);       // by itself Mongrel stays home
            Assert.Contains(FeudState.Of(plain)!.Notes, n => n.Contains("stays home: Mongrel"));
            Assert.DoesNotContain(FeudFinder.Mongrel, GameSource.Fielders(data));
            Assert.Contains(RaidRules.FlotsamNinjas, GameSource.Fielders(data));

            Assert.True(DustlifeRules.Allow(FeudFinder.Mongrel));
            Assert.False(DustlifeRules.Allow(FeudFinder.Mongrel));                  // said twice: one change
            var allowed = GameSource.Build(data, on).War;
            var rule = Assert.Single(Modules.Raids.Of(allowed)!.Cfg.Rules, r => r.Faction == FeudFinder.Mongrel);
            Assert.Equal([Lore.HolyNation], rule.Enemies);
            Assert.Contains(FeudState.Of(allowed)!.Notes, n => n.StartsWith("rules in effect"));

            DustlifeRules.Forbid(RaidRules.Berserkers);
            Assert.DoesNotContain(Modules.Raids.Of(GameSource.Build(data, on).War)!.Cfg.Rules, r => r.Faction == RaidRules.Berserkers);

            DustlifeRules.Reset();
            DustlifeRules.JoinMainWar(FeudFinder.Mongrel);
            var main = (Modules.Warfare)GameSource.Build(data, new DustlifeSettings()).War.GetModule("warfare")!;
            Assert.Contains(FeudFinder.Mongrel, main.Cfg.FactionKeys);              // it can take towns and keep them
            Assert.False(DustlifeRules.JoinMainWar(""));
            Assert.False(DustlifeRules.AddFeud("x", "x"));
        }
        finally
        {
            DustlifeRules.Reset();
        }

        var after = (Modules.Warfare)GameSource.Build(data, new DustlifeSettings()).War.GetModule("warfare")!;
        Assert.DoesNotContain(FeudFinder.Mongrel, after.Cfg.FactionKeys);
    }

    [Fact]
    public void A_rules_file_gives_the_same_five_rules_and_a_bad_one_is_named_not_obeyed()
    {
        DustlifeRules.Reset();
        var rules = DustlifeRules.Read();
        string said = RulesFile.Apply("My Overhaul.mod", """
            {
              // a mod author's note
              "_comment": "Mongrel fights back",
              "allow": ["18891-rebirth.mod", 7, ""],
              "forbid": ["42257-rebirth.mod"],
              "feuds": [["b", "a"], ["a", "a"], ["only one"]],
              "squads": { "18891-rebirth.mod": "12345-My Overhaul.mod", "x": 3 },
              "mainWar": ["18891-rebirth.mod"],
              "conquer": true,
            }
            """, rules);
        Assert.Equal(["18891-rebirth.mod"], rules.Allowed);
        Assert.Equal(["42257-rebirth.mod"], rules.Forbidden);
        Assert.Equal(["18891-rebirth.mod"], rules.MainWar);
        Assert.True(rules.Feud("a", "b") && rules.Feud("b", "a"));
        Assert.Single(rules.Feuds);
        Assert.Equal("12345-My Overhaul.mod", rules.Squads["18891-rebirth.mod"]);
        Assert.Contains("5 rules taken", said);
        Assert.Contains("5 wrong entries skipped", said);
        Assert.Contains("unknown parts ignored: conquer", said);
        Assert.DoesNotContain("_comment", said);

        var none = DustlifeRules.Read();
        Assert.Contains("not valid JSON", RulesFile.Apply("Broken.mod", "{ \"allow\": [", none));
        Assert.Contains("one JSON object", RulesFile.Apply("List.mod", "[1, 2]", none));
        Assert.False(none.Any);                                                     // a refused file changes nothing
        Assert.False(DustlifeRules.Read().Any);                                     // and a file never touches what code mods asked for
    }

    [Fact]
    public void The_file_beside_each_mod_in_the_load_order_is_read_once_and_a_huge_one_is_refused()
    {
        string root = Path.Combine(Path.GetTempPath(), "dustlife-rules-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "A"));
            Directory.CreateDirectory(Path.Combine(root, "B"));
            Directory.CreateDirectory(Path.Combine(root, "C"));
            File.WriteAllText(Path.Combine(root, "A", RulesFile.FileName), "{ \"forbid\": [\"f1\"] }");
            File.WriteAllText(Path.Combine(root, "B", RulesFile.FileName), new string(' ', RulesFile.MaxBytes + 1));
            var rules = DustlifeRules.Read();
            var notes = RulesFile.ReadAll(
                [("A.mod", Path.Combine(root, "A", "A.mod")), ("A2.mod", Path.Combine(root, "A", "A2.mod")), ("B.mod", Path.Combine(root, "B", "B.mod")),
                 ("C.mod", Path.Combine(root, "C", "C.mod")), ("gone.mod", Path.Combine(root, "nowhere", "gone.mod"))], rules);
            Assert.Equal(2, notes.Count);                                           // A once, B refused; C and the missing folder have none
            Assert.Contains("rules file of A.mod: 1 rules taken", notes[0]);
            Assert.Contains("rules file of B.mod: not read, it is over", notes[1]);
            Assert.Equal(["f1"], rules.Forbidden);
        }
        finally
        {
            foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.Delete(f);   // the test's own temp files
            foreach (string d in Directory.GetDirectories(root)) Directory.Delete(d);
            Directory.Delete(root);
        }
    }
}
