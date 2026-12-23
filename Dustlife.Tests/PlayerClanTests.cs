using Dustlife.Game;

namespace Dustlife.Tests;

/// <summary>Every player clan is watched, on Meitou's multiplayer roster and without it.</summary>
public class PlayerClanTests
{
    sealed record Faction(int Index);
    sealed record Seat(Faction Faction);
    sealed record Roster(IReadOnlyList<Seat> Seats);
    sealed record World(Roster Players);

    [Fact]
    public void WithoutARosterOnlyThePlayerFaction() => Assert.Equal([4], GameSource.PlayerFactions(new object(), 4));

    [Fact]
    public void EverySeatsClanOnce()
    {
        var world = new World(new Roster([new(new(4)), new(new(9)), new(new(9)), new(new(-1))]));
        Assert.Equal([4, 9], GameSource.PlayerFactions(world, 4).Order());
    }
}
