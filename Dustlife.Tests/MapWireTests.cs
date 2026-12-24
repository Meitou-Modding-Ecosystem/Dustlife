// Dustlife (A-Life for Kenshi) for Meitou: the war map sent to joined players. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;
using Dustlife.Game;

namespace Dustlife.Tests;

[Collection("api")]
public sealed class MapWireTests
{
    static DustlifeView Sample() => new()
    {
        Hours = 75.5,
        Sieges = [new SiegeView(3, "Stack", -40000, 10000, "hn", "The Holy Nation", "uc", "United Cities", 2, 80, 40)],
        Plans = [new PlanView("Heft", "Bast", 12400, -87200, "uc", "United Cities", "The Holy Nation", 3, 30)],
        Marching = [new BandView(9, 1, 2, "uc", "United Cities", BandRole.Traveller, 7, "かりく", "Stack", false)],
        Flipped = [new FlippedPlaceView(4, "Bast", 5, 6, PlaceKind.Resource, "hn", "The Holy Nation", "nobody")],
    };

    static DustlifeView Read(byte[] bytes) => DustlifeView.Read(new BinaryReader(new MemoryStream(bytes)));

    [Fact]
    public void AJoinedPlayerGetsTheSameMarkers()
    {
        var sent = Sample();
        var got = Read(sent.Bytes());
        Assert.Equal(sent.Hours, got.Hours);
        Assert.Equal(sent.Sieges, got.Sieges);
        Assert.Equal(sent.Plans, got.Plans);
        Assert.Equal(sent.Marching, got.Marching);
        Assert.Equal(sent.Flipped, got.Flipped);
        Assert.Equal(DustlifeMapUi.Make(sent), DustlifeMapUi.Make(got));
        Assert.Same(sent.Bytes(), sent.Bytes());
    }

    [Fact]
    public void ALiveSquadIsNotCalledNearForAnotherPlayer()
    {
        var sent = new DustlifeView { Marching = [new BandView(1, 0, 0, "uc", "United Cities", BandRole.Invader, 7, "", "", true)] };
        Assert.False(Read(sent.Bytes()).Marching[0].LiveSquad);
    }

    [Fact]
    public void ManyEntriesAndLongNamesAreCut()
    {
        var band = new BandView(1, 0, 0, "uc", new string('x', 5000), BandRole.Invader, 7, "", "", false);
        var got = Read(new DustlifeView { Marching = [.. Enumerable.Repeat(band, 5000)] }.Bytes());
        Assert.Equal(DustlifeView.MaxEntries, got.Marching.Count);
        Assert.Equal(DustlifeView.MaxName, got.Marching[0].FactionName.Length);
    }

    [Fact]
    public void ABrokenPacketIsRefused()
    {
        byte[] good = Sample().Bytes();
        for (int n = 0; n < good.Length; n++) Assert.ThrowsAny<IOException>(() => Read(good[..n]));
        byte[] other = [.. good];
        other[0] = 99;
        Assert.Throws<InvalidDataException>(() => Read(other));
    }

    [Fact]
    public void TheDrawnSnapshotsWarWins()
    {
        var sent = Sample();
        try
        {
            DustlifeView.Publish(new DustlifeView { Hours = 1 });
            Assert.Same(sent, DustlifeView.In([new object(), sent]));
            Assert.Contains("1 towns besieged", DustlifeSystem.LocalStatus("x", long.MaxValue / 2, [sent]));
        }
        finally { DustlifeView.Publish(null); }
        Assert.Contains("no war on your World Map yet", DustlifeSystem.LocalStatus("x", long.MaxValue / 2, []));
    }
}
