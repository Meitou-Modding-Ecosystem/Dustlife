// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

public class RaidRuleTests
{
    sealed class Relations(params (int A, int B)[] hostile) : IRelations
    {
        public bool Hostile(int a, int b) => hostile.Any(h => (h.A == a && h.B == b) || (h.A == b && h.B == a));

        public bool HostileToPlayer(int faction) => false;
    }

    /// <summary>Rebirth and a Holy Farm in the Flotsam Ninjas' reach, Blister Hill (a town) and a far farm out of it; the main war runs too.</summary>
    static (World W, IRelations Rel, Raids Raids, Warfare War) North(ulong seed, bool defended = true)
    {
        var w = new World();
        w.Rng.State = seed * 0x9E3779B97F4A7C15UL;
        int hn = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false);
        int fl = w.AddFaction(RaidRules.FlotsamNinjas, "Flotsam Ninjas", false, false);
        w.AddPlace("safe", "Flotsam Safehouse", new Vector2(-46200, -63700), PlaceKind.Territory, 1, fl);
        w.AddPlace("rebirth", "Rebirth", new Vector2(-47300, -55600), PlaceKind.Resource, 2, hn);
        w.AddPlace("farm", "Holy Farm", new Vector2(-30000, -70000), PlaceKind.Resource, 2, hn);
        w.AddPlace("blister", "Blister Hill", new Vector2(-40000, -45000), PlaceKind.Base, 3, hn);
        w.AddPlace("far", "Holy Farm", new Vector2(40000, 40000), PlaceKind.Resource, 2, hn);
        var war = new Warfare(new WarfareConfig { FactionKeys = [Lore.HolyNation], ClaimsHold = true, SeedGarrisons = defended });
        w.AddModule(war);
        var raids = new Raids(RaidRules.Config());
        w.AddModule(raids);
        w.StartNew();
        return (w, new Relations((hn, fl)), raids, war);
    }

    [Fact]
    public void Raiders_hit_places_in_reach_and_never_hold_one()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var (w, rel, raids, _) = North(seed);
            int hn = w.FindFaction(Lore.HolyNation), fl = w.FindFaction(RaidRules.FlotsamNinjas);
            var targets = new HashSet<string>();
            for (int h = 1; h <= 24 * 90; h++)
            {
                w.Advance(h, rel);
                foreach (var e in w.Events) if (e.Key == "raid") targets.Add(w.Places[e.Place].Key);
                w.Events.Clear();
                Assert.DoesNotContain(w.Bands, b => b.Alive && b.Owner == RaidRules.Name && b.State == BandState.Siege);   // a raid is never a siege
            }

            Assert.True(raids.Sent >= 15, $"seed {seed}: {raids.Sent} raids in 90 days");
            Assert.True(raids.Fights + raids.Arrived > 0, $"seed {seed}: no raid fought or arrived");
            Assert.Subset(new HashSet<string> { "rebirth", "farm" }, targets);                 // never the town, never the farm out of reach
            Assert.Equal(1, w.Places.Count(p => p.Owner == fl));                               // they hold what they held
            Assert.Equal(4, w.Places.Count(p => p.Owner == hn));
            Assert.True(w.Bands.Count(b => b.Alive && b.Owner == RaidRules.Name) <= 2, $"seed {seed}: more than one raid out");
        }
    }

    [Fact]
    public void A_raid_that_meets_no_defender_tells_it_frees_prisoners_at_rebirth_and_goes_home()
    {
        var (w, rel, raids, _) = North(3, defended: false);
        var rebirth = w.Places[w.FindPlace("rebirth")];
        Assert.NotNull(raids.Force(w, rebirth, rel, 9000));
        var party = w.Bands.Where(b => b.Owner == RaidRules.Name).ToList();
        Assert.Equal(2, party.Count);
        Assert.All(party, b => Assert.True(Vector2.Distance(b.Pos, rebirth.Pos) <= 9000));
        var told = new List<string>();
        for (float h = 0.25f; h <= 24 && party.Any(b => b.Alive); h += 0.25f)
        {
            w.Advance(h, rel);
            told.AddRange(w.Events.Select(e => e.Key));
            w.Events.Clear();
        }

        Assert.Contains("raid", told);
        Assert.Contains("raid_sacked", told);
        Assert.Contains("raid_freed", told);
        Assert.Equal(1, raids.Sacked);
        Assert.InRange(raids.Freed, 2, 6);
        Assert.All(party, b => Assert.False(b.Alive));                                                              // back home and off the map
        Assert.Equal(w.FindFaction(Lore.HolyNation), rebirth.Owner);                           // and Rebirth is still the Holy Nation's
    }

    [Fact]
    public void No_raid_without_hostility_in_the_games_relations_and_none_in_front_of_the_player()
    {
        var (w, _, raids, _) = North(1);
        var peace = new Relations();
        for (int h = 1; h <= 24 * 30; h++) w.Advance(h, peace);
        Assert.Equal(0, raids.Sent);
        Assert.True(raids.NoTarget > 0);

        var (w2, rel2, raids2, _) = North(1);
        w2.PlayerPos.Add(w2.Places[w2.FindPlace("safe")].Pos);
        for (int h = 1; h <= 24 * 30; h++) w2.Advance(h, rel2);
        Assert.Equal(0, raids2.Sent);
        Assert.True(raids2.NearPlayer > 0);
    }

    [Fact]
    public void A_raid_party_that_never_comes_home_is_written_off_even_as_a_real_squad_and_the_next_raid_goes()
    {
        var (w, rel, raids, _) = North(4);
        Assert.NotNull(raids.Force(w, w.Places[w.FindPlace("rebirth")], rel, 9000));
        foreach (var b in w.Bands.Where(b => b.Owner == RaidRules.Name)) b.External = true;     // the game has them; the last man sits in a cage
        long sent = raids.Sent;
        for (int h = 1; h <= 24 * 12; h++) w.Advance(h, rel);
        Assert.True(raids.Strays > 0, "the stuck party was never written off");
        Assert.True(raids.Sent > sent, $"no raid after the stuck one: sent {raids.Sent}, still out {raids.StillOut}");
    }

    [Fact]
    public void The_raids_state_survives_a_save()
    {
        var (w, rel, raids, _) = North(2);
        for (int h = 1; h <= 24 * 20; h++) w.Advance(h, rel);
        using var ms = new MemoryStream();
        WorldSave.Write(w, ms);
        var (w2, _, raids2, _) = North(9);
        ms.Position = 0;
        WorldSave.Read(w2, ms);
        Assert.Equal(raids.Sent, raids2.Sent);
        Assert.Equal(raids.Next[RaidRules.FlotsamNinjas], raids2.Next[RaidRules.FlotsamNinjas]);
    }

    [Fact]
    public void The_rules_name_only_the_approved_raiders_and_the_test_command_is_listed()
    {
        var cfg = RaidRules.Config();
        Assert.Equal([RaidRules.FlotsamNinjas, RaidRules.Berserkers, RaidRules.BandOfBones], cfg.Rules.Select(r => r.Faction));
        Assert.True(cfg.Rules[0].NoBases);
        Assert.Contains("Admag", cfg.Rules[2].Never);
        Assert.All(cfg.Rules, r => Assert.True(RaidRules.Squads.ContainsKey(r.Faction)));
        Assert.Contains("raid", DustlifeSystem.AdminSubcommands);
        Assert.Contains("raid <place>", DustlifeSystem.AdminUsage);
        Assert.False(new DustlifeSettings().Raids);                                            // a test: off by default
    }
}

public class RecorderTests
{
    sealed class War : IRelations
    {
        public bool Hostile(int a, int b) => a != b;
        public bool HostileToPlayer(int faction) => false;
    }

    [Fact]
    public void The_recorder_writes_a_map_line_events_and_one_line_a_day_that_read_back_as_json()
    {
        var w = new World();
        w.Rng.State = 7;
        int a = w.AddFaction(Lore.HolyNation, "The Holy Nation", false, false), b = w.AddFaction(Lore.Shek, "Shek Kingdom", false, false);
        w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, a);
        w.AddPlace("squin", "Squin", new Vector2(20000, 0), PlaceKind.Base, 3, b);
        w.AddModule(new Warfare(Lore.ReferenceWar(1)));
        w.StartNew();
        var text = new StringWriter();
        var rec = new Recorder(text);
        var rel = new War();
        for (int h = 1; h <= 24 * 30; h++)
        {
            w.Advance(h, rel);
            if (h % 100 == 0) w.Emit(EventType.Info, a, b, 0, Vector2.Zero, 2, "war_truce", "The Holy Nation");
            rec.Step(w);
        }

        var lines = text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => System.Text.Json.JsonDocument.Parse(l).RootElement).ToList();
        Assert.Equal("map", lines[0].GetProperty("t").GetString());
        Assert.Equal(2, lines[0].GetProperty("places").GetArrayLength());
        var days = lines.Where(l => l.GetProperty("t").GetString() == "day").ToList();
        Assert.Equal(Enumerable.Range(0, 31), days.Select(d => d.GetProperty("day").GetInt32()));
        Assert.All(days, d => Assert.Equal(2, d.GetProperty("places").GetArrayLength()));
        Assert.Contains(days, d => d.GetProperty("bands").GetArrayLength() > 0);
        var evs = lines.Where(l => l.GetProperty("t").GetString() == "ev").ToList();
        Assert.NotEmpty(evs);
        Assert.Equal(evs.Select(e => e.GetProperty("seq").GetInt64()).Distinct().Count(), evs.Count);     // each event once
        Assert.Equal(lines.Count, rec.Lines);
        Assert.Contains("record", DustlifeSystem.AdminSubcommands);
    }
}
