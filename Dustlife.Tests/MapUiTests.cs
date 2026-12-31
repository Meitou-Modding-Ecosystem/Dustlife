// Dustlife (A-Life for Kenshi) for Meitou: tests for IStateHashed, DustlifeView, and DustlifeMapUi. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Meitou.Simulation;

namespace Dustlife.Tests;

[Collection("api")]
public sealed class MapUiTests
{
    [Fact]
    public void DustlifeSystem_ImplementsIStateHashed()
    {
        Assert.True(typeof(IStateHashed).IsAssignableFrom(typeof(DustlifeSystem)));
    }

    [Fact]
    public void DustlifeView_And_MapUi_ShowSiegesFlippedPlacesAndMarchingBands()
    {
        var w = new Core.World();
        int hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false);
        int uc = w.AddFaction(Lore.UnitedCities, "United Cities", false, false);
        int fauna = w.AddFaction("fauna", "Beak Things", true, false);

        int stack = w.AddPlace("town:stack", "Stack", new Vector2(-40000, 10000), PlaceKind.Base, 50, hn);
        int bast = w.AddPlace("town:bast", "Bast", new Vector2(12400, -87200), PlaceKind.Territory, 10, uc);
        // Flip Bast to HN so it counts as conquered
        w.Places[bast].Owner = hn;

        // Besieging band at Stack
        w.Bands.Add(new Band
        {
            Id = 1, Faction = uc, Size = 8, SizeMax = 8, State = BandState.Siege, Role = BandRole.Invader,
            Pos = new Vector2(-40000, 10000), Target = stack,
        });
        // Marching warband
        w.Bands.Add(new Band
        {
            Id = 2, Faction = hn, Size = 6, SizeMax = 6, State = BandState.Moving, Role = BandRole.Invader,
            Pos = new Vector2(1000, -2000), Target = bast, External = true,
            Leader = new Leader { Id = 1, Name = "Karik" },
        });
        // Fauna band should be excluded from map markers
        w.Bands.Add(new Band
        {
            Id = 3, Faction = fauna, Size = 5, SizeMax = 5, State = BandState.Moving, Role = BandRole.Fauna,
            Pos = new Vector2(5000, 5000),
        });

        var view = DustlifeView.Capture(w);

        var siege = Assert.Single(view.Sieges);
        Assert.Equal("Stack", siege.PlaceName);
        Assert.Equal("United Cities", siege.BesiegerName);
        Assert.Equal(1, siege.BesiegerBands);

        var flipped = Assert.Single(view.Flipped);
        Assert.Equal("Bast", flipped.PlaceName);
        Assert.Equal("The Holy Nation", flipped.HolderName);
        Assert.Equal("United Cities", flipped.OrigHolderName);

        var marching = Assert.Single(view.Marching);
        Assert.Equal("Karik", marching.LeaderName);
        Assert.Equal("Bast", marching.TargetName);
        Assert.True(marching.LiveSquad);

        var markers = DustlifeMapUi.Make(view);
        Assert.Equal(3, markers.Count);
        Assert.Contains(markers, m => m.Label == "Stack [SIEGE]" && m.FromLevel == 0);
        Assert.Contains(markers, m => m.Label == "Bast (The Holy Nation)" && m.FromLevel == 0);
        Assert.Contains(markers, m => m.Group == "Movement" && m.FromLevel == 1 && m.Tooltip!.Contains("Karik") && m.Tooltip.Contains("Active squad near you"));
    }

    [Fact]
    public void NewWorld_ClearsPublishedView()
    {
        var w = new Core.World();
        DustlifeView.Publish(DustlifeView.Capture(w));
        Assert.NotNull(DustlifeView.Current);

        DustlifeApi.NewWorld();
        Assert.Null(DustlifeView.Current);
    }
}
