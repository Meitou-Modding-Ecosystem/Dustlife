// Dustlife (A-Life for Kenshi) for Meitou: Fiefdom compatibility regression tests (Bugs 1.1, 1.3, 1.4). Author: PZA. Licence: GPLv3 or later.
using Dustlife.Game;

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
    }

    [Fact]
    public void Supply_lines_node_id_prepends_town_prefix_once()
    {
        Assert.Equal("town:1234-gamedata.base", SupplyLinesLink.NodeId("1234-gamedata.base"));
        Assert.Equal("town:1234-gamedata.base", SupplyLinesLink.NodeId("town:1234-gamedata.base"));
    }
}
