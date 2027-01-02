// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Tests;

/// <summary>
/// Behaviour parity of the per-tick allocation pass: reusable buffers must keep the same results and counters.
/// </summary>
public sealed class PerfParityTests
{
    sealed class Relations(params (int A, int B)[] hostile) : IRelations
    {
        public bool Hostile(int a, int b) => hostile.Any(h => (h.A == a && h.B == b) || (h.A == b && h.B == a));

        public bool HostileToPlayer(int faction) => false;
    }

    [Fact]
    public void Cutters_returns_empty_without_scanning_when_every_place_is_supplied()
    {
        var w = new World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false), sk = w.AddFaction("sk", "Shek", false, false);
        int home = w.AddPlace("h", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        int farm = w.AddPlace("f", "Holy Farm", new Vector2(10000, 0), PlaceKind.Resource, 2, hn);
        int enemy = w.AddPlace("e", "Enemy", new Vector2(20000, 0), PlaceKind.Territory, 1, sk);
        w.Roads = new Roads();
        w.Roads.Add(home, enemy, 10000);
        w.Roads.Add(enemy, farm, 10000);
        var rel = new Relations((hn, sk));
        long found = w.Roads.CuttersFound;
        Assert.Empty(w.Roads.Cutters(w, hn, [true, true, true], rel));
        Assert.Equal(found, w.Roads.CuttersFound);
        Assert.Equal(found, w.Roads.BlockedByPlace);

        // With the farm cut off, the enemy place between it and the base is the cutter, as before.
        Assert.Equal([enemy], w.Roads.Cutters(w, hn, [true, false, true], rel));
    }

    [Fact]
    public void Economy_profiles_are_cached_but_follow_profile_list_changes_and_keep_first_duplicates()
    {
        var w = new World();
        int uc = w.AddFaction("uc", "United Cities", false, false);
        w.AddPlace("heft", "Heft", Vector2.Zero, PlaceKind.Base, 3, uc);
        var cfg = new EconomyConfig
        {
            Profiles =
            [
                new EconomyProfile { Faction = "uc", FoodMult = 2 },
                new EconomyProfile { Faction = "uc", FoodMult = 5 },
            ],
        };
        var e = new Economy(cfg);
        w.AddModule(e);
        w.StartNew();
        w.Tick(0.25f, new Relations());
        Assert.Equal(3 * 2, e.ProdFood[uc], 0.001f);                     // first duplicate wins, as List.Find did

        cfg.Profiles = [new EconomyProfile { Faction = "uc", FoodMult = 4 }];
        w.Tick(0.25f, new Relations());
        Assert.Equal(3 * 4, e.ProdFood[uc], 0.001f);
    }

    [Fact]
    public void A_bloc_member_without_its_own_base_still_has_its_cut_roads_checked()
    {
        var w = new World();
        int uc = w.AddFaction("uc", "United Cities", false, false);
        int st = w.AddFaction("st", "Slave Traders", false, false);
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int basePlace = w.AddPlace("h", "Heft", Vector2.Zero, PlaceKind.Base, 3, uc);
        int block = w.AddPlace("b", "Blocked Waystation", new Vector2(10000, 0), PlaceKind.Territory, 1, hn);
        int farm = w.AddPlace("f", "Slave Farm", new Vector2(20000, 0), PlaceKind.Resource, 2, st);
        w.Roads = new Roads();
        w.Roads.Add(basePlace, block, 10000);
        w.Roads.Add(block, farm, 10000);
        var e = new Economy(new EconomyConfig { CutRoads = true, Profiles = [new EconomyProfile { Faction = "st", PoolOf = "uc" }] });
        w.AddModule(e);
        w.StartNew();
        var rel = new Relations((uc, hn), (st, hn));
        w.Tick(0.25f, rel);

        Assert.Equal(uc, e.PoolOf(w, st));
        Assert.Equal(0, w.Factions[st].Bases);
        Assert.True(e.CutHours > 0);
        Assert.Equal(3, e.ProdFood[uc], 0.001f);                        // only Heft produces; the cut farm contributes nothing
    }
}
