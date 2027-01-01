// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Meitou.Data.Gameplay;

namespace Dustlife.Tests;

/// <summary>
/// Place-key rules, home keys, the Swamp, Drin/Shark and ruin guards, on synthetic worlds.
/// </summary>
public sealed class PlaceRulesTests
{
    sealed class Relations(params (int A, int B)[] hostile) : IRelations
    {
        public bool Hostile(int a, int b) => hostile.Any(h => (h.A == a && h.B == b) || (h.A == b && h.B == a));

        public bool HostileToPlayer(int faction) => false;
    }

    [Fact]
    public void Drin_is_recognized_by_placement_key_or_record_id_when_renamed()
    {
        var byKey = new MapTown("144-rebirth-INGAME", "Renamed Drin", Vector2.Zero, 4, "uc");
        var byRecord = new MapTown("renamed-site", "Anything", Vector2.Zero, 4, "uc", RecordId: "55653-rebirth.mod");
        var oldName = new MapTown("old-site", "Drin", Vector2.Zero, 4, "uc");
        var other = new MapTown("other-site", "Other Ruin", Vector2.Zero, 4, "uc", RecordId: "1-other.mod");
        Assert.Equal((PlaceKind.Base, 1), GameMap.KindOf(byKey, false, true));
        Assert.Equal((PlaceKind.Base, 1), GameMap.KindOf(byRecord, false, true));
        Assert.Equal((PlaceKind.Base, 1), GameMap.KindOf(oldName, false, true));
        Assert.Equal((PlaceKind.Territory, 1), GameMap.KindOf(other, false, true));
    }

    [Fact]
    public void PickHome_ranks_unique_names_towns_cap_resource_and_id_and_skips_dead_or_unheld_places()
    {
        var w = new World();
        int f = w.AddFaction("f", "Faction", false, false), other = w.AddFaction("o", "Other", false, false);
        var center = new Vector2(100000, 0);
        // A shared-name town loses to a unique-name farm; dead, player, locked, frozen or lair places are never homes.
        int sharedTown = w.AddPlace("shared-town", "Shared", center, PlaceKind.Base, 3, f);
        w.AddPlace("namesake", "Shared", center + new Vector2(1000, 0), PlaceKind.Base, 3, other);
        int uniqueFarm = w.AddPlace("unique-farm", "Unique Farm", center, PlaceKind.Resource, 2, f);
        int ruin = w.AddPlace("dead", "Dead Camp", center, PlaceKind.Base, 3, f);
        w.Places[ruin].Ruin = true;
        int locked = w.AddPlace("locked", "Locked Town", center, PlaceKind.Base, 3, f);
        w.Places[locked].Locked = true;
        int frozen = w.AddPlace("frozen", "Frozen Town", center, PlaceKind.Base, 3, f);
        w.Places[frozen].Active = false;
        int playerOwned = w.AddPlace("player", "Player Town", center, PlaceKind.Base, 3, f);
        w.Places[playerOwned].PlayerOwned = true;
        int outside = w.AddPlace("outside", "Far Town", center + new Vector2(99999, 0), PlaceKind.Base, 3, f);
        Assert.Equal(uniqueFarm, w.FindPlace("unique-farm"));
        Assert.Equal(uniqueFarm, FeudFinder.PickHome(w, f, center, 5000)!.Id);
        Assert.NotEqual(sharedTown, FeudFinder.PickHome(w, f, center, 5000)!.Id);
        Assert.NotEqual(outside, FeudFinder.PickHome(w, f, center, 5000)!.Id);

        // With two unique towns, the bigger cap wins; then the higher resource; then the lower id.
        int big = w.AddPlace("big", "Big Town", center, PlaceKind.Base, 3, f);
        w.Places[big].Cap = 6;
        Assert.Equal(big, FeudFinder.PickHome(w, f, center, 5000)!.Id);
        int richer = w.AddPlace("richer", "Rich Town", center, PlaceKind.Base, 5, f);
        w.Places[richer].Cap = 6;
        Assert.Equal(richer, FeudFinder.PickHome(w, f, center, 5000)!.Id);

        // A tier override ranks by the loaded data's kind/resource/cap even after a theatre turned the places into bases.
        w.Places[uniqueFarm].Kind = PlaceKind.Base;
        w.Places[uniqueFarm].Cap = 2;
        w.Places[uniqueFarm].Resource = 1;
        var tiers = new Dictionary<string, FeudFinder.PlaceTier>
        {
            ["unique-farm"] = new(PlaceKind.Resource, 2, 2),
            ["big"] = new(PlaceKind.Base, 3, 6),
            ["richer"] = new(PlaceKind.Territory, 5, 6),
        };
        Assert.Equal(big, FeudFinder.PickHome(w, f, center, 5000, null, tiers)!.Id);
    }

    [Fact]
    public void Theatre_home_keys_are_what_the_war_protects_and_resolve_after_a_load_changes_owners()
    {
        var w = new World();
        int f1 = w.AddFaction("f1", "F1", false, false), f2 = w.AddFaction("f2", "F2", false, false), enemy = w.AddFaction("e", "Enemy", false, false);
        var center = new Vector2(100000, 0);
        int lost = w.AddPlace("stale-key", "Old F2", center + new Vector2(100, 0), PlaceKind.Base, 3, f2);
        w.Places[lost].Owner = enemy;                                    // in the save, F2 lost its old seat
        int f1home = w.AddPlace("f1-home", "New F1", center, PlaceKind.Base, 3, f1);
        int f2home = w.AddPlace("f2-home", "New F2", center + new Vector2(1000, 0), PlaceKind.Base, 3, f2);
        var theatre = new MinorTheatre("front.test", center, 10000, ["f1", "f2"], 96, ["Old F1", "Old F2"])
        {
            HomeKeys = ["stale-key"],
        };
        Assert.Equal(["stale-key"], theatre.War().Doctrines[0].Never);

        w.AddModule(new FeudState([theatre], [], false));
        var war = new Warfare(theatre.War());
        w.AddModule(war);
        w.StartNew();

        var tiers = new Dictionary<string, FeudFinder.PlaceTier>
        {
            ["stale-key"] = new(PlaceKind.Base, 3, 4),
            ["f1-home"] = new(PlaceKind.Base, 3, 4),
            ["f2-home"] = new(PlaceKind.Base, 3, 4),
        };
        GameSource.ResolveTheatreHomes(w, tiers);

        var resolved = Assert.Single(FeudState.TheatresOf(w));
        Assert.Equal(["f1-home", "f2-home"], resolved.HomeKeys);
        Assert.Equal(["f1-home", "f2-home"], war.Cfg.Doctrines[0].Never);
        Assert.Equal(f1home, w.FindPlace("f1-home"));
        Assert.Equal(f2home, w.FindPlace("f2-home"));
        Assert.Same(resolved, resolved.ResolveHomes(w));                // already resolved: kept as it was
    }

    [Fact]
    public void Swamp_apply_skips_ruins_and_resolves_renamed_clan_seats_once()
    {
        var w = new World();
        int hounds = w.AddFaction(SwampTheatre.Hounds, "Hounds", false, false);
        int rats = w.AddFaction(SwampTheatre.StoneRats, "Stone Rats", false, false);
        int ninjas = w.AddFaction(SwampTheatre.SwampNinjas, "Swamp Ninjas", false, false);
        int swampers = w.AddFaction(SwampTheatre.Swampers, "Swampers", false, false);
        // Renamed seats: Blunt is the Stone Rats' new village, Wetlands Hideout the Swamp Ninjas' hideout; Rot still carries its old name.
        int blunt = w.AddPlace("blunt", "Blunt", new Vector2(-47300, 49300), PlaceKind.Resource, 2, rats);
        int wetlands = w.AddPlace("wetlands", "Wetlands Hideout", new Vector2(-44000, 52000), PlaceKind.Resource, 2, ninjas);
        int rot = w.AddPlace("rot", "Rot", new Vector2(-40500, 30600), PlaceKind.Resource, 2, hounds);
        int deadRot = w.AddPlace("dead-rot", "Rot", new Vector2(-46000, 48000), PlaceKind.Territory, 1, hounds);
        w.Places[deadRot].Ruin = true;
        int outside = w.AddPlace("outside", "Blunt", new Vector2(90000, 90000), PlaceKind.Resource, 2, hounds);
        int shark = w.AddPlace("shark", "Shark", new Vector2(-47040, 48137), PlaceKind.Base, 3, swampers);

        int set = SwampTheatre.Apply(w);
        Assert.Equal(blunt, w.FindPlace("blunt"));
        Assert.Equal((PlaceKind.Base, rats), (w.Places[blunt].Kind, w.Places[blunt].Owner));
        Assert.Equal((PlaceKind.Base, ninjas), (w.Places[wetlands].Kind, w.Places[wetlands].Owner));
        Assert.Equal((PlaceKind.Base, hounds), (w.Places[rot].Kind, w.Places[rot].Owner));
        Assert.True(w.Places[deadRot].Ruin);
        Assert.Equal((PlaceKind.Resource, hounds), (w.Places[outside].Kind, w.Places[outside].Owner));
        Assert.Equal((PlaceKind.Base, swampers), (w.Places[shark].Kind, w.Places[shark].Owner));
        Assert.True(set >= 3);

        Assert.Equal(set, SwampTheatre.Apply(w));                       // setting twice changes nothing
    }

    [Fact]
    public void FeudFinder_and_theatres_skip_dead_ruins()
    {
        var w = new World();
        int big = w.AddFaction("big", "Big", false, false);
        int a = w.AddFaction("a", "A", false, false), b = w.AddFaction("b", "B", false, false), c = w.AddFaction("c", "C", false, false);
        w.AddPlace("cap", "Capital", Vector2.Zero, PlaceKind.Base, 3, big);
        w.AddPlace("a1", "A Town", new Vector2(100000, 0), PlaceKind.Base, 3, a);
        int ruin = w.AddPlace("a2", "A Ruin", new Vector2(105000, 0), PlaceKind.Resource, 2, b);
        w.Places[ruin].Ruin = true;
        int onlyRuin = w.AddPlace("c1", "C Ruin", new Vector2(-100000, 0), PlaceKind.Resource, 2, c);
        w.Places[onlyRuin].Ruin = true;
        var plan = FeudFinder.Find(w, (x, y) => (x == a && y == b) || (x == b && y == a), new FeudFinder.Options { Majors = ["big"] });
        Assert.Empty(plan.Theatres);                                    // b holds only a ruin, so there is no feud ground
        var theatre = new MinorTheatre("front.test", new Vector2(-100000, 0), 10000, ["c"], 96, ["C Ruin"]);
        Assert.Equal(0, theatre.Apply(w));                              // the dead ruin is not made a seat
        Assert.True(w.Places[onlyRuin].Ruin);
        Assert.True(w.Places[ruin].Ruin);
    }

    [Fact]
    public void Raid_selectors_match_place_keys_and_never_target_a_ruin()
    {
        var w = new World();
        int raider = w.AddFaction("raider", "Raider", false, false), enemy = w.AddFaction("enemy", "Enemy", false, false);
        int home = w.AddPlace("home", "Home", Vector2.Zero, PlaceKind.Base, 3, raider);
        int farm = w.AddPlace("farm-key", "Renamed Farm", new Vector2(10000, 0), PlaceKind.Resource, 2, enemy);
        int dead = w.AddPlace("dead-key", "Dead Farm", new Vector2(12000, 0), PlaceKind.Resource, 2, enemy);
        w.Places[dead].Ruin = true;
        var rel = new Relations((raider, enemy));
        var rule = new RaidRule { Faction = "raider", Enemies = ["enemy"], Range = 50000, PartySize = 1 };
        var raids = new Raids(new RaidsConfig { Rules = [rule] });
        w.StartNew();
        w.Rng.State = 1;
        var pick = raids.Pick(w, rule, raider, rel);
        Assert.NotNull(pick);
        Assert.Equal(farm, pick!.Value.Target.Id);
        Assert.False(Raids.Named(rule.Never, w.Places[farm]));
        Assert.True(Raids.Named(["farm-key"], w.Places[farm]));
        Assert.True(Raids.Named(["Renamed Farm"], w.Places[farm]));
        Assert.True(Raids.Named(["farm-key"], w.Places[farm]));

        rule.Never = ["farm-key"];
        Assert.Null(raids.Pick(w, rule, raider, rel));                  // the only live target is excluded by its key
        rule.Never = [];
        w.Places[farm].Ruin = true;
        Assert.Null(raids.Pick(w, rule, raider, rel));                  // dead ruins are never raid targets
        Assert.Null(raids.Force(w, w.Places[farm], rel, 100));
        Assert.Equal(farm, w.FindPlace("farm-key"));
        Assert.Equal(home, w.FindPlace("home"));
    }

    [Fact]
    public void Doctrine_place_rules_match_keys_after_a_rename()
    {
        var w = new World();
        w.Rng.State = 1;
        int hn = w.AddFaction("hn", "Holy Nation", false, false), sk = w.AddFaction("sk", "Shek", false, false);
        w.AddPlace("squin-key", "Renamed Squin", new Vector2(-40000, 0), PlaceKind.Base, 3, sk);
        w.AddPlace("admag-key", "Renamed Admag", new Vector2(-40000, 20000), PlaceKind.Base, 3, sk);
        int stack = w.AddPlace("stack-key", "Renamed Stack", new Vector2(40000, 0), PlaceKind.Base, 3, hn);
        w.AddPlace("blister-key", "Renamed Blister Hill", new Vector2(40000, 20000), PlaceKind.Base, 3, hn);
        w.AddPlace("farm-key", "Renamed Farm", new Vector2(0, 0), PlaceKind.Resource, 2, hn);
        w.AddPlace("ruin-key", "Renamed Ruin", new Vector2(0, 15000), PlaceKind.Territory, 1, hn);
        var doctrine = new Doctrine { Faction = "sk", Never = ["farm-key"], Order = ["stack-key"] };
        var cfg = new WarfareConfig { ExpansionAggression = 1, Doctrines = [doctrine] };
        var war = new Warfare(cfg);
        w.AddModule(war);
        w.StartNew();
        var rel = new Relations((hn, sk));
        for (int i = 0; i < 10 * 24 * 4; i++) w.Tick(0.25f, rel);

        Assert.True(war.Fired.Ordered > 0);
        Assert.Contains(w.Events.Concat(w.Chronicle), e => e.Type == EventType.Invasion && e.A == sk && e.Place == stack);
        Assert.DoesNotContain(w.Events.Concat(w.Chronicle), e => e.Type == EventType.Invasion && e.A == sk && e.Place == w.FindPlace("farm-key"));
    }
}
