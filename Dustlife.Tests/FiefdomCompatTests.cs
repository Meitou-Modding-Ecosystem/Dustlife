// Dustlife (A-Life for Kenshi) for Meitou: Fiefdom compatibility regression tests (Bugs 1.1, 1.3, 1.4). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Game;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace Dustlife.Tests;

public sealed class FiefdomCompatTests
{
    [Fact]
    public void Player_shop_is_skipped_in_siege_food_trades()
    {
        HashSet<int> clans = [1, 7];

        // Fiefdom City Property merchant: human faction on shop party and/or squad
        Assert.True(DustlifeSystem.IsPlayerShop(clans, shopFaction: 1, shopSquadFaction: 1));
        Assert.True(DustlifeSystem.IsPlayerShop(clans, shopFaction: 7, shopSquadFaction: null));
        Assert.True(DustlifeSystem.IsPlayerShop(clans, shopFaction: -1, shopSquadFaction: 1));

        // Normal NPC shop in a besieged town is not skipped
        Assert.False(DustlifeSystem.IsPlayerShop(clans, shopFaction: 2, shopSquadFaction: 2));
        Assert.False(DustlifeSystem.IsPlayerShop(clans, shopFaction: 2, shopSquadFaction: null));
    }

    [Fact]
    public void Autonomous_or_independent_squads_are_excluded_from_active_player_positions()
    {
        Assert.False(GameSource.IsAutonomousFlags(autonomous: false, independent: false));
        Assert.True(GameSource.IsAutonomousFlags(autonomous: true, independent: false));
        Assert.True(GameSource.IsAutonomousFlags(autonomous: false, independent: true));
        Assert.True(GameSource.IsAutonomousFlags(autonomous: true, independent: true));

        using var world = new Meitou.Simulation.World(new WorldSettings { Threads = 1 }, new OpenGroundWalkability((_, _) => 0f));
        var activeSq = new Squad { Id = world.Squads.NextId(), TemplateId = "active", Faction = 1 };
        var autoSq = new Squad { Id = world.Squads.NextId(), TemplateId = "residents", Faction = 1, Autonomous = true };
        var indepSq = new Squad { Id = world.Squads.NextId(), TemplateId = "guards", Faction = 1, Independent = true };
        world.Squads.Add(activeSq);
        world.Squads.Add(autoSq);
        world.Squads.Add(indepSq);

        void Spawn(int squadId, float x, float z)
        {
            var hot = new CharacterHot { Alive = true, Position = new Vector3(x, 0f, z) };
            var cold = new CharacterCold { Faction = 1, IsPlayer = true, SquadId = squadId };
            world.Characters.Spawn(hot, cold, 0);
        }

        Spawn(activeSq.Id, 100f, 200f);
        Spawn(autoSq.Id, 5000f, 6000f);
        Spawn(indepSq.Id, 9000f, 8000f);

        var into = new List<Vector2>();
        GameSource.FillPlayerPositions(world, [1], into);
        var pos = Assert.Single(into);
        Assert.Equal(new Vector2(100f, 200f), pos);
    }

    [Fact]
    public void Supply_lines_node_id_prepends_town_prefix_once()
    {
        Assert.Equal("town:1234-gamedata.base", SupplyLinesLink.NodeId("1234-gamedata.base"));
        Assert.Equal("town:1234-gamedata.base", SupplyLinesLink.NodeId("town:1234-gamedata.base"));
    }
}
