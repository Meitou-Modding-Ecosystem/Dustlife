// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

public class MinorTheatreTests
{
    /// <summary>The feud as the game's records have it: the Reavers against the others, the Crab Raiders against the Skeleton Bandits.</summary>
    sealed class Feud(World w) : IRelations
    {
        readonly int _re = w.FindFaction(MinorTheatres.Reavers), _sk = w.FindFaction(MinorTheatres.SkeletonBandits), _cr = w.FindFaction(MinorTheatres.CrabRaiders);

        public bool Hostile(int a, int b) => a != b && (a == _re || b == _re || (a == _sk && b == _cr) || (a == _cr && b == _sk));
        public bool HostileToPlayer(int faction) => false;
    }

    static World SouthEast(out int uc)
    {
        var w = new World();
        uc = w.AddFaction(Lore.UnitedCities, "United Cities", false, false);
        int re = w.AddFaction(MinorTheatres.Reavers, "Reavers", false, false);
        int sk = w.AddFaction(MinorTheatres.SkeletonBandits, "Skeleton Bandits", false, false);
        int cr = w.AddFaction(MinorTheatres.CrabRaiders, "Crab Raiders", false, false);
        w.AddPlace("ark", "Ark", new Vector2(103200, 27000), PlaceKind.Resource, 2, re);
        w.AddPlace("rc", "Reaver Camp", new Vector2(87100, 34900), PlaceKind.Resource, 2, re);
        w.AddPlace("iron", "Iron HQ", new Vector2(91200, 54300), PlaceKind.Resource, 2, sk);
        w.AddPlace("crab", "Crab Town", new Vector2(141300, 54100), PlaceKind.Resource, 2, cr);
        w.AddPlace("cv", "Crab Village", new Vector2(118000, 46200), PlaceKind.Resource, 2, cr);
        w.AddPlace("fish", "Fishing Village", new Vector2(96000, 60000), PlaceKind.Resource, 2, uc);      // a UC place inside the circle
        w.AddPlace("far", "Reaver Camp", new Vector2(-90000, -90000), PlaceKind.Resource, 2, re);          // a namesake far outside
        return w;
    }

    [Fact]
    public void Only_the_feuds_own_places_inside_the_circle_become_seats()
    {
        var w = SouthEast(out int uc);
        Assert.Equal(5, MinorTheatres.SouthEast.Apply(w));
        Assert.Equal(PlaceKind.Base, w.Places[w.FindPlace("iron")].Kind);
        Assert.Equal(2, w.Places[w.FindPlace("iron")].Cap);
        var fish = w.Places[w.FindPlace("fish")];
        Assert.Equal((PlaceKind.Resource, uc), (fish.Kind, fish.Owner));
        Assert.Equal(PlaceKind.Resource, w.Places[w.FindPlace("far")].Kind);
        Assert.Equal(5, MinorTheatres.SouthEast.Apply(w));                                                 // setting it twice changes nothing
    }

    [Fact]
    public void The_war_runs_the_feuds_factions_only_and_names_every_home()
    {
        var cfg = MinorTheatres.SouthEast.War();
        Assert.True(cfg.Scoped);
        Assert.DoesNotContain(Lore.UnitedCities, cfg.FactionKeys);
        Assert.Equal(MinorTheatres.SouthEast.Factions.Length, cfg.Doctrines.Count);
        Assert.All(cfg.Doctrines, d => Assert.Contains("Iron HQ", d.Never));
    }

    [Fact]
    public void Ninety_days_of_feud_take_no_home_and_nothing_of_anyone_else()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var w = SouthEast(out int uc);
            w.Rng.State = seed * 0x9E3779B97F4A7C15UL;
            MinorTheatres.SouthEast.Apply(w);
            var war = new Warfare(MinorTheatres.SouthEast.War());
            w.AddModule(war);
            w.StartNew();
            var rel = new Feud(w);
            for (int h = 1; h <= 24 * 90; h++) w.Advance(h, rel);
            Assert.Equal(w.FindFaction(MinorTheatres.Reavers), w.Places[w.FindPlace("ark")].Owner);
            Assert.Equal(w.FindFaction(MinorTheatres.SkeletonBandits), w.Places[w.FindPlace("iron")].Owner);
            Assert.Equal(w.FindFaction(MinorTheatres.CrabRaiders), w.Places[w.FindPlace("crab")].Owner);
            Assert.Equal(uc, w.Places[w.FindPlace("fish")].Owner);
            Assert.Equal(w.FindFaction(MinorTheatres.Reavers), w.Places[w.FindPlace("far")].Owner);
            Assert.Contains(w.Events, e => e.Type == EventType.Battle);                                   // a rule that never fires is a failed test
        }
    }
}

public class FeudCommandTests
{
    sealed class Feud(World w) : IRelations
    {
        readonly int _re = w.FindFaction(MinorTheatres.Reavers);

        public bool Hostile(int a, int b) => a != b && (a == _re || b == _re);
        public bool HostileToPlayer(int faction) => false;
    }

    static World Two()
    {
        var w = new World();
        int re = w.AddFaction(MinorTheatres.Reavers, "Reavers", false, false);
        int sk = w.AddFaction(MinorTheatres.SkeletonBandits, "Skeleton Bandits", false, false);
        w.AddFaction(Lore.UnitedCities, "United Cities", false, false);
        w.AddPlace("rc", "Reaver Camp", new Vector2(82100, 46900), PlaceKind.Resource, 2, re);
        w.AddPlace("iron", "Iron HQ", new Vector2(91200, 54300), PlaceKind.Resource, 2, sk);
        w.AddPlace("fish", "Fishing Village", new Vector2(96000, 60000), PlaceKind.Resource, 2, w.FindFaction(Lore.UnitedCities));
        return w;
    }

    [Fact]
    public void The_command_is_known_and_says_why_when_no_minor_war_runs()
    {
        Assert.Contains("feud", DustlifeSystem.AdminSubcommands);
        Assert.Contains("feud <place>", DustlifeSystem.AdminUsage);
        var w = Two();
        w.StartNew();
        Assert.Contains("no minor war is running", DustlifeSystem.FeudOn(w, new Feud(w), "Iron HQ"));
    }

    [Fact]
    public void A_crew_marches_on_the_place_from_at_most_nine_kilometres_and_the_answer_says_where()
    {
        var w = Two();
        MinorTheatres.SouthEast.Apply(w);
        var cfg = MinorTheatres.SouthEast.War();
        cfg.SeedGarrisons = false;                                       // nobody is free: the command raises a crew at the Reaver camp
        w.AddModule(new Warfare(cfg));
        w.StartNew();
        var rel = new Feud(w);
        string answer = DustlifeSystem.FeudOn(w, rel, "iron hq");
        Assert.Matches(@"^Reavers band \d+ \(\d+\), a crew raised at Reaver Camp, marches on Iron HQ now from \(-?\d+, -?\d+\), 9000 away; Iron HQ is at \(91200, 54300\) \(a test command\)$", answer);
        var band = Assert.Single(w.Bands, b => b.Alive);
        Assert.Equal((BandState.Moving, BandRole.Invader, MinorTheatres.SouthEast.Name), (band.State, band.Role, band.Owner));
        Assert.Equal(w.Places[w.FindPlace("iron")].Id, band.Target);
        Assert.InRange(Vector2.Distance(band.Pos, new Vector2(91200, 54300)), 8990, 9010);

        Assert.Contains("the nearest free crew", DustlifeSystem.FeudOn(w, rel, "Iron HQ"));        // now one is free
        Assert.Contains("is not in front.southeast", DustlifeSystem.FeudOn(w, rel, "Fishing Village"));
        Assert.Contains("no held place named 'Nowhere'", DustlifeSystem.FeudOn(w, rel, "Nowhere"));
    }
}
