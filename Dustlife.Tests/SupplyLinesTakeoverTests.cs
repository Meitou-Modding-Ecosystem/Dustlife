// Dustlife (A-Life for Kenshi) for Meitou: Supply Lines takeover tests (design section 6). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

public class SupplyLinesTakeoverTests
{
    sealed class MockEconomyApi
    {
        public const int Version = 1;
        public static bool Active { get; set; } = true;
        public static double FoodStock = 120.0;
        public static double ArmsStock = 40.0;
        public static int ConsumeCalls;

        public static double Stock(string node, string good) => good == "food" ? FoodStock : good == "arms" ? ArmsStock : 0;

        public static bool TryConsume(string node, string good, double amount, string reason)
        {
            ConsumeCalls++;
            if (good == "food" && FoodStock >= amount) { FoodStock -= amount; return true; }
            if (good == "arms" && ArmsStock >= amount) { ArmsStock -= amount; return true; }
            return false;
        }
    }

    [Fact]
    public void EconomyReadsFromSupplyLinesAndPaysRaisesViaTryConsume()
    {
        MockEconomyApi.Active = true;
        MockEconomyApi.FoodStock = 120.0;
        MockEconomyApi.ArmsStock = 40.0;
        MockEconomyApi.ConsumeCalls = 0;

        var link = new SupplyLinesLink(() => typeof(MockEconomyApi));
        Assert.True(link.Active);

        var eco = new Economy(new EconomyConfig());
        eco.External = link;

        var w = new World();
        int uc = w.AddFaction("United Cities", "United Cities", false, false);
        int baseId = w.AddPlace("town:heft", "Heft", Vector2.Zero, PlaceKind.Base, 10, uc);
        w.AddModule(eco);
        w.StartNew();

        eco.Tick(w, 1.0f, new FlatRelations());
        Assert.Equal(120.0f, eco.Food[uc], 3);
        Assert.Equal(40.0f, eco.Arms[uc], 3);
        Assert.True(eco.CanRaise(w, uc, 10));

        eco.PayRaise(w, uc, 10, baseId);
        Assert.Equal(1, eco.ExternalRaises);
        Assert.Equal(2, MockEconomyApi.ConsumeCalls);
        Assert.True(MockEconomyApi.ArmsStock < 40.0);
        Assert.True(MockEconomyApi.FoodStock < 120.0);
    }

    /// <summary>As the real one: a place is known by its node id (<c>town:&lt;placement id&gt;</c>) only.</summary>
    static class StrictApi
    {
        public const int Version = 6;
        public static bool Active => true;
        public static double Food = 500, Arms = 200;
        public static double Stock(string node, string good) => node != "town:21-Newwworld-INGAME" ? 0 : good == "food" ? Food : good == "arms" ? Arms : 0;
        public static bool TryConsume(string node, string good, double amount, string reason)
        {
            if (node != "town:21-Newwworld-INGAME") return false;
            if (good == "food") Food -= amount; else Arms -= amount;
            return true;
        }
    }

    [Fact]
    public void A_place_is_asked_for_by_its_node_id_so_the_war_can_raise_bands_beside_supply_lines()
    {
        var link = new SupplyLinesLink(() => typeof(StrictApi));
        var eco = new Economy(new EconomyConfig()) { External = link };
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false);
        int mines = w.AddPlace("21-Newwworld-INGAME", "Holy Mines", Vector2.Zero, PlaceKind.Base, 10, hn);   // the game's key: no "town:"
        w.AddModule(eco);
        w.StartNew();
        eco.Tick(w, 1.0f, new FlatRelations());
        Assert.Equal(500f, eco.Food[hn], 3);                                // read 0 before the fix
        Assert.Equal(200f, eco.Arms[hn], 3);
        Assert.True(eco.CanRaise(w, hn, 6));
        eco.PayRaise(w, hn, 6, mines);
        Assert.Equal(1, eco.ExternalRaises);
        Assert.True(StrictApi.Arms < 200);
        Assert.True(link.Stocked > 0);
        Assert.Equal("town:x", SupplyLinesLink.NodeId("town:x"));          // a node id is left as it is
    }

    static class SwitchedApi
    {
        public const int Version = 4;
        public static bool Active => true;
        public static bool Enabled { get; set; } = true;
        public static double Stock(string node, string good) => 0;
        public static bool TryConsume(string node, string good, double amount, string reason) => false;
    }

    [Fact]
    public void RunningFollowsSupplyLinesOwnSwitch()
    {
        var link = new SupplyLinesLink(() => typeof(SwitchedApi));
        SwitchedApi.Enabled = true;
        Assert.True(link.Running);
        SwitchedApi.Enabled = false;                                        // its setting, or `supply off`
        Assert.False(link.Running);
        Assert.False(new SupplyLinesLink(() => null).Running);              // not installed
        MockEconomyApi.Active = true;
        Assert.True(new SupplyLinesLink(() => typeof(MockEconomyApi)).Running);   // an older one without Enabled
    }

    sealed class FlatRelations : IRelations
    {
        public bool Hostile(int a, int b) => false;
        public bool Allied(int a, int b) => a == b;
        public bool HostileToPlayer(int f) => false;
    }
}
