// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Meitou.Simulation;

namespace Dustlife.Tests;

public sealed class TownImpactTests
{
    sealed class FakeImpactHost : ITownImpactHost
    {
        public readonly HashSet<int> Registered = [];
        public readonly Dictionary<int, List<BuildingInfo>> Buildings = [];
        public readonly List<(string Key, float Amount, int Attacker)> Damaged = [];
        public readonly List<(string Key, bool Destroyed)> RuinCalls = [];
        public int BuildingsOfCalls;

        public bool IsRegistered(int site) => Registered.Contains(site);

        public IReadOnlyList<BuildingInfo> BuildingsOf(int site)
        {
            BuildingsOfCalls++;
            return Buildings.TryGetValue(site, out var list) ? list : [];
        }

        public bool DamageBuilding(string buildingKey, float amount, int attackerGameFaction)
        {
            Damaged.Add((buildingKey, amount, attackerGameFaction));
            foreach (var list in Buildings.Values)
            {
                int i = list.FindIndex(b => b.Key == buildingKey);
                if (i < 0) continue;
                var b = list[i];
                if (!b.CanRuin || b.Destroyed) return false;
                float next = MathF.Max(0, b.Condition - amount);
                list[i] = b with { Condition = next, Destroyed = next <= 0 };
                return true;
            }
            return false;
        }

        public bool SetRuined(string buildingKey, bool destroyed)
        {
            RuinCalls.Add((buildingKey, destroyed));
            foreach (var list in Buildings.Values)
            {
                int i = list.FindIndex(b => b.Key == buildingKey);
                if (i < 0) continue;
                var b = list[i];
                if (!b.CanRuin || b.Destroyed == destroyed) return false;
                list[i] = b with { Destroyed = destroyed, Condition = destroyed ? 0f : 1f };
                return true;
            }
            return false;
        }
    }

    static (Core.World War, int StackId, int HnId, int ShekId) MakeWorld()
    {
        var w = new Core.World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int shek = w.AddFaction("shek", "Shek Kingdom", false, false);
        int stack = w.AddPlace("town_stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        return (w, stack, hn, shek);
    }

    [Fact]
    public void Fall_banks_ruins_offscreen_and_applies_gates_first_when_town_loads()
    {
        var (w, stack, hn, shek) = MakeWorld();
        var host = new FakeImpactHost();
        host.Buildings[10] =
        [
            new("b_shop", IsGate: false, IsWall: false, IsShop: true, IsBar: false, Destroyed: false, Condition: 1f, CanRuin: true),
            new("b_house", IsGate: false, IsWall: false, IsShop: false, IsBar: false, Destroyed: false, Condition: 1f, CanRuin: true),
            new("b_gate", IsGate: true, IsWall: false, IsShop: false, IsBar: false, Destroyed: false, Condition: 1f, CanRuin: true),
            new("b_player", IsGate: false, IsWall: false, IsShop: false, IsBar: false, Destroyed: false, Condition: 1f, CanRuin: false),
        ];

        var impact = new TownImpact();
        var siteOf = new Dictionary<int, int> { [stack] = 10 };
        int[] gameFac = [100, 200];

        // Capture event happens while town is unloaded
        var fall = new WorldEvent(1, 10, EventType.Capture, shek, hn, stack, Vector2.Zero, 3, "captured", ["Stack", "Shek"]);
        impact.Step(w, [fall], host, siteOf, gameFac, damageEnabled: true, restoreEnabled: true);

        Assert.Empty(host.RuinCalls);
        Assert.Equal(2, impact.Wear["town_stack"].PendingRuins);

        // Town loads -> gate and non-shop house ruined; player building untouched; max ruined cap (floor(3*0.65)=1? wait: 3*0.65=1.95 -> 1)
        // With 3 ruinable buildings and MaxRuinedFraction 0.65, floor(1.95) = 1 ruined building, gate first!
        host.Registered.Add(10);
        impact.OnTownLoaded(10);
        impact.Step(w, [], host, siteOf, gameFac, damageEnabled: true, restoreEnabled: true);

        Assert.Single(host.RuinCalls);
        Assert.Equal(("b_gate", true), host.RuinCalls[0]);
        Assert.DoesNotContain(host.RuinCalls, c => c.Key == "b_player");
        Assert.DoesNotContain(host.Damaged, d => d.Key == "b_player");
        Assert.Equal(1, impact.BuildingsRuined);
    }

    [Fact]
    public void Peacetime_restores_level_ruins_back_to_standing()
    {
        var (w, stack, hn, _) = MakeWorld();
        var host = new FakeImpactHost();
        host.Registered.Add(10);
        host.Buildings[10] =
        [
            new("b_ruin_gate", IsGate: true, IsWall: false, IsShop: false, IsBar: false, Destroyed: true, Condition: 0f, CanRuin: true),
            new("b_ruin_house", IsGate: false, IsWall: false, IsShop: false, IsBar: false, Destroyed: true, Condition: 0f, CanRuin: true),
        ];

        var impact = new TownImpact(new TownImpactConfig { RestoreIntervalHours = 24, PeaceQuietHours = 0 });
        var siteOf = new Dictionary<int, int> { [stack] = 10 };
        int[] gameFac = [100, 200];
        var rel = new AlwaysPeaceful();

        // Prime clock at 0, then advance 30 hours of peace
        impact.Step(w, [], host, siteOf, gameFac, damageEnabled: true, restoreEnabled: true);
        w.Advance(30, rel);
        impact.Step(w, [], host, siteOf, gameFac, damageEnabled: true, restoreEnabled: true);

        Assert.Single(host.RuinCalls);
        Assert.Equal(("b_ruin_gate", false), host.RuinCalls[0]);
        Assert.Equal(1, impact.BuildingsRestored);
    }

    [Theory]
    [InlineData(PlaceKind.Base, false, true)]
    [InlineData(PlaceKind.Base, true, true)]                     // Supply Lines never rebuilds towns: Dustlife still does
    [InlineData(PlaceKind.Resource, false, true)]
    [InlineData(PlaceKind.Resource, true, false)]
    [InlineData(PlaceKind.Territory, false, true)]
    [InlineData(PlaceKind.Territory, true, false)]
    public void Leaves_ruins_to_Supply_Lines_but_still_repairs_towns(PlaceKind kind, bool supplyLines, bool repaired)
    {
        var w = new Core.World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int place = w.AddPlace("p", "Place", Vector2.Zero, kind, 3, hn);
        var host = new FakeImpactHost();
        host.Registered.Add(10);
        host.Buildings[10] = [new("b", IsGate: false, IsWall: false, IsShop: false, IsBar: false, Destroyed: true, Condition: 0f, CanRuin: true)];
        var impact = new TownImpact(new TownImpactConfig { RestoreIntervalHours = 24, PeaceQuietHours = 0 });
        var siteOf = new Dictionary<int, int> { [place] = 10 };

        impact.Step(w, [], host, siteOf, [100], true, true, supplyLines);
        w.Advance(30, new AlwaysPeaceful());
        impact.Step(w, [], host, siteOf, [100], true, true, supplyLines);

        Assert.Equal(repaired, host.RuinCalls.Contains(("b", false)));
    }

    [Fact]
    public void A_repair_banked_before_Supply_Lines_came_waits_for_it()
    {
        var w = new Core.World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int place = w.AddPlace("p", "Place", Vector2.Zero, PlaceKind.Territory, 1, hn);
        var host = new FakeImpactHost();
        host.Buildings[10] = [new("b", IsGate: false, IsWall: false, IsShop: false, IsBar: false, Destroyed: true, Condition: 0f, CanRuin: true)];
        var impact = new TownImpact(new TownImpactConfig { RestoreIntervalHours = 24, PeaceQuietHours = 0 });
        var siteOf = new Dictionary<int, int> { [place] = 10 };
        impact.Step(w, [], host, siteOf, [100], true, true);
        w.Advance(30, new AlwaysPeaceful());
        impact.Step(w, [], host, siteOf, [100], true, true);     // banked: the place isn't loaded
        Assert.Equal(1, impact.Wear["p"].PendingRestores);

        host.Registered.Add(10);
        impact.Step(w, [], host, siteOf, [100], true, true, ruinsRebuiltElsewhere: true);
        Assert.Empty(host.RuinCalls);
    }

    [Fact]
    public void Town_takeovers_are_off_until_the_player_turns_them_on() => Assert.False(new DustlifeSettings().TownTakeovers);

    [Fact]
    public void Vanilla_town_changed_event_does_not_stack_extra_ruins()
    {
        var (w, stack, hn, shek) = MakeWorld();
        var host = new FakeImpactHost();
        var impact = new TownImpact();
        var siteOf = new Dictionary<int, int> { [stack] = 10 };
        var vanilla = new WorldEvent(1, 10, EventType.Capture, shek, hn, stack, Vector2.Zero, 3, "town_changed", ["Stack", "Shek", "HN"]);

        impact.Step(w, [vanilla], host, siteOf, [100, 200], damageEnabled: true, restoreEnabled: true);

        Assert.Empty(impact.Wear);
    }

    [Fact]
    public void Save_and_load_round_trip_preserves_wear_and_state_hash()
    {
        var (w, stack, hn, shek) = MakeWorld();
        var impact = new TownImpact();
        var host = new FakeImpactHost();
        var fall = new WorldEvent(1, 12, EventType.Capture, shek, hn, stack, Vector2.Zero, 3, "captured", ["Stack", "Shek"]);
        impact.Step(w, [fall], host, new Dictionary<int, int> { [stack] = 10 }, [100, 200], true, true);

        var h1 = new StateHasher();
        impact.Hash(ref h1);

        using var ms = new MemoryStream();
        impact.Write(ms);
        ms.Position = 0;

        var loaded = new TownImpact();
        int count = loaded.Read(ms);
        Assert.Equal(1, count);

        var h2 = new StateHasher();
        loaded.Hash(ref h2);
        Assert.Equal(h1.Value, h2.Value);
        Assert.Equal(impact.Wear["town_stack"].PendingRuins, loaded.Wear["town_stack"].PendingRuins);
    }

    [Fact]
    public void Idle_loaded_town_does_not_query_buildings_every_step()
    {
        var (w, stack, _, _) = MakeWorld();
        var host = new FakeImpactHost();
        host.Registered.Add(10);
        host.Buildings[10] = [new("b_house", IsGate: false, IsWall: false, IsShop: false, IsBar: false, Destroyed: false, Condition: 1f, CanRuin: true)];

        var impact = new TownImpact(new TownImpactConfig { RestoreIntervalHours = 72, PeaceQuietHours = 0 });
        var siteOf = new Dictionary<int, int> { [stack] = 10 };
        var rel = new AlwaysPeaceful();

        // Peaceful town accumulates PeaceHours (so _wear contains it), but has no pending ruins, damage or restores.
        impact.Step(w, [], host, siteOf, [100], damageEnabled: true, restoreEnabled: true);
        w.Advance(10, rel);
        for (int i = 0; i < 20; i++)
            impact.Step(w, [], host, siteOf, [100], damageEnabled: true, restoreEnabled: true);

        Assert.True(impact.Wear.ContainsKey("town_stack"));
        Assert.Equal(0, host.BuildingsOfCalls);
    }

    [Fact]
    public void World_StepDue_matches_Advance()
    {
        var (w, _, _, _) = MakeWorld();
        var rel = new AlwaysPeaceful();
        Assert.False(w.StepDue(1.0)); // unprimed clock: Advance only sets LastTick
        Assert.Equal(0, w.Advance(1.0, rel));
        Assert.False(w.StepDue(1.05));
        Assert.True(w.StepDue(1.0 + w.Cfg.TickHours));
        Assert.True(w.Advance(1.0 + w.Cfg.TickHours, rel) > 0);
        Assert.False(w.StepDue(1.0 + w.Cfg.TickHours));
    }

    sealed class AlwaysPeaceful : IRelations
    {
        public bool Hostile(int a, int b) => false;
        public bool HostileToPlayer(int faction) => false;
    }
}
