// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

public class SiegeCampTests
{
    sealed class Relations(params (int A, int B)[] hostile) : IRelations
    {
        public bool Hostile(int a, int b) => hostile.Any(h => (h.A == a && h.B == b) || (h.A == b && h.B == a));
        public bool HostileToPlayer(int faction) => false;
    }

    sealed class FakeGame : ISquadHost
    {
        public readonly Dictionary<int, (string Tag, bool Dead, int Size, Vector2 Pos, Vector2 Goal)> Squads = [];
        public readonly HashSet<int> Unloaded = [];
        int _next = 100;
        public bool CanGiveBack => true;
        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag) { Squads[_next] = (tag, false, 8, at, goal); return _next++; }
        public void Send(int squad, Vector2 goal) => Squads[squad] = Squads[squad] with { Goal = goal };
        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => Squads.TryGetValue(squad, out var s) ? (s.Dead, s.Size, s.Pos) : null;
        public IEnumerable<(int Squad, string Tag)> Tagged() => Squads.Select(x => (x.Key, x.Value.Tag));
        public bool Loaded(int squad) => !Unloaded.Contains(squad);
        public bool GiveBack(int squad) => Squads.Remove(squad);
        public readonly List<(int Squad, Vector2 At, float Loose)> Gathers = [];
        public bool Gather(int squad, Vector2 at, float loose)
        {
            if (Vector2.Distance(Squads[squad].Pos, at) <= loose) return false;
            Gathers.Add((squad, at, loose));
            return true;
        }
    }

    sealed class OneShared : ISharedSquads
    {
        public readonly HashSet<int> Held = [];
        public int Cap => 1;
        public bool Holds(int band) => Held.Contains(band);
        public bool Claim(int band) => Held.Contains(band) || (Held.Count < Cap && Held.Add(band));
        public void Release(int band) => Held.Remove(band);
    }

    /// <summary>Stack held by the Holy Nation, <paramref name="n"/> Shek bands besieging it from the east.</summary>
    static (World W, List<Band> Bands, Relations Rel) Siege(int n)
    {
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false);
        int sk = w.AddFaction(Lore.Shek, "Shek", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        w.AddPlace("squin", "Squin", new Vector2(80000, 0), PlaceKind.Base, 3, sk);
        w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
        w.StartNew();
        var bands = new List<Band>();
        for (int i = 0; i < n; i++)
        {
            var b = w.FindBand(w.SpawnBand(sk, 1, BandRole.Invader, new Vector2(1000, 0), "warfare"))!;
            b.Target = stack;
            b.TargetPos = Vector2.Zero;
            b.State = BandState.Siege;
            b.StayUntil = 1e9;
            bands.Add(b);
        }

        return (w, bands, new Relations((hn, sk)));
    }

    static readonly Vector2 Near = new(5000, 4000);                 // 5.0 km from the siege line, 4.1 km from the camp point

    [Fact]
    public void A_siege_near_the_player_fills_up_with_real_camps_one_a_sync_outside_the_town()
    {
        var (w, bands, _) = Siege(3);
        var game = new FakeGame();
        var squads = new Squads(Lore.Squads());

        squads.Sync(w, game, [new Vector2(0, 30000)]);                 // far away: the siege stays in the simulation
        Assert.Empty(game.Squads);

        squads.Sync(w, game, [Near]);
        var first = Assert.Single(game.Squads).Value;
        Assert.Equal(squads.Cfg.CampDistance, Vector2.Distance(first.Pos, Vector2.Zero), 1f);   // outside the town, on the besiegers' side
        Assert.True(first.Pos.X > 0);
        Assert.Equal(first.Pos, first.Goal);                           // it stays there
        squads.Sync(w, game, [Near]);
        squads.Sync(w, game, [Near]);
        Assert.Equal(3, game.Squads.Count);                            // it swells
        Assert.Equal(3, squads.CampsHandedOver);
        Assert.All(bands, b => Assert.True(b.External && b.State == BandState.Siege));
        Assert.Equal(3, squads.Camps.Count);
    }

    [Fact]
    public void Camps_take_none_of_the_squads_on_the_roads_nor_of_those_all_mods_share()
    {
        var (w, bands, _) = Siege(4);
        var march = w.FindBand(w.SpawnBand(1, 1, BandRole.Invader, new Vector2(9000, 4000), "warfare"))!;
        w.Send(march, 0, BandRole.Invader);
        var game = new FakeGame();
        var shared = new OneShared();
        var cfg = Lore.Squads();
        cfg.MaxSquads = 1;
        cfg.MaxSiegeCamps = 3;
        var squads = new Squads(cfg) { Shared = shared };

        for (int i = 0; i < 6; i++) squads.Sync(w, game, [Near]);
        Assert.Equal(3, squads.Camps.Count);                           // the camps' own allowance, and no more
        Assert.True(squads.AtCampCap > 0);
        Assert.True(march.External);                                   // the one squad on the roads still came
        Assert.Equal([march.Id], shared.Held);                         // and it alone holds a shared one
        Assert.Equal(4, game.Squads.Count);
        Assert.Equal(1, bands.Count(b => !b.External));
    }

    [Fact]
    public void A_marching_squad_that_reaches_its_siege_becomes_a_camp_and_frees_its_place()
    {
        var (w, _, rel) = Siege(0);
        var march = w.FindBand(w.SpawnBand(1, 1, BandRole.Invader, new Vector2(9000, 4000), "warfare"))!;
        w.Send(march, 0, BandRole.Invader);
        var game = new FakeGame();
        var shared = new OneShared();
        var squads = new Squads(Lore.Squads()) { Shared = shared };
        squads.Sync(w, game, [Near]);
        Assert.True(shared.Holds(march.Id));
        int id = squads.SquadOf[march.Id];

        game.Squads[id] = game.Squads[id] with { Pos = new Vector2(1200, 0) };     // it walked to the town: the band arrives and besieges
        squads.Sync(w, game, [Near]);
        w.Tick(0.25f, rel);
        Assert.Equal(BandState.Siege, march.State);
        squads.Sync(w, game, [Near]);
        Assert.Contains(march.Id, squads.Camps);
        Assert.Equal(1, squads.CampsFromMarch);
        Assert.False(shared.Holds(march.Id));                          // its place on the roads is free again
    }

    [Fact]
    public void A_camp_stays_while_the_player_is_near_and_goes_back_to_the_siege_line_when_they_leave()
    {
        var (w, bands, _) = Siege(1);
        var game = new FakeGame();
        var squads = new Squads(Lore.Squads());
        squads.Sync(w, game, [Near]);
        int id = squads.SquadOf[bands[0].Id];
        game.Unloaded.Add(id);                                         // a stand-in at its camp, nobody in sight

        for (int i = 0; i < 10; i++) squads.Sync(w, game, [Near]);
        Assert.Single(game.Squads);                                    // it is not taken away just for standing at its goal
        Assert.Equal(0, squads.GivenBackAtGoal);

        var away = new Vector2(0, 60000);
        for (int i = 0; i < squads.Cfg.FarSyncs; i++) squads.Sync(w, game, [away]);
        Assert.Empty(game.Squads);
        Assert.False(bands[0].External);
        Assert.Equal(BandState.Siege, bands[0].State);                 // the siege goes on in the simulation
        Assert.Equal(1000, Vector2.Distance(bands[0].Pos, Vector2.Zero), 1f);

        squads.Sync(w, game, [Near]);                                  // and it is a camp again as soon as they come back (no day's wait)
        Assert.Single(game.Squads);
    }

    [Fact]
    public void A_beaten_camp_ends_its_band_and_camps_can_be_switched_off()
    {
        var (w, bands, _) = Siege(2);
        var game = new FakeGame();
        var squads = new Squads(Lore.Squads());
        squads.Sync(w, game, [Near]);
        int id = squads.SquadOf.Values.Single();
        game.Squads[id] = game.Squads[id] with { Dead = true };        // the player (or the town) wiped the camp
        squads.Sync(w, game, []);
        Assert.Equal(1, bands.Count(b => b.Alive));
        Assert.Empty(squads.Camps);

        var (w2, _, _) = Siege(2);
        var cfg = Lore.Squads();
        cfg.SiegeCamps = false;
        var off = new Squads(cfg);
        var game2 = new FakeGame();
        for (int i = 0; i < 4; i++) off.Sync(w2, game2, [Near]);
        Assert.Empty(game2.Squads);
    }

    [Fact]
    public void A_camp_in_view_that_wanders_off_is_walked_back_to_its_point()
    {
        var (w, bands, _) = Siege(1);
        var game = new FakeGame();
        var squads = new Squads(Lore.Squads());
        squads.Sync(w, game, [Near]);
        int id = squads.SquadOf[bands[0].Id];
        var camp = game.Squads[id].Pos;

        squads.Sync(w, game, [Near]);
        Assert.Empty(game.Gathers);                                    // at its point: left alone

        game.Squads[id] = game.Squads[id] with { Pos = camp + new Vector2(0, 3000) };   // its own patrol routine took it away
        squads.Sync(w, game, [Near]);
        var back = Assert.Single(game.Gathers);
        Assert.Equal(camp, back.At);                                   // the same point, not one seen from where it wandered to
        Assert.Equal(1, squads.CampGathered);

        game.Unloaded.Add(id);                                         // out of sight: the stand-in's goal is still the camp, no order needed
        squads.Sync(w, game, [Near]);
        Assert.Equal(camp, game.Squads[id].Goal);
        Assert.Single(game.Gathers);
    }

    [Fact]
    public void Camps_walk_in_once_the_place_is_ready_to_fall()
    {
        var (w, bands, _) = Siege(1);
        var game = new FakeGame();
        var squads = new Squads(Lore.Squads());
        squads.Sync(w, game, [Near]);
        int id = squads.SquadOf[bands[0].Id];
        Assert.Equal(0, squads.CampAssaults);

        var wf = (Warfare)w.GetModule("warfare")!;
        wf.Ps[bands[0].Target].Phase = 3;
        squads.Sync(w, game, [Near]);
        Assert.Equal(Vector2.Zero, Assert.Single(game.Gathers).At);    // into the town itself
        squads.Sync(w, game, [Near]);
        Assert.Equal(1, squads.CampAssaults);                          // counted once

        var cfg = Lore.Squads();
        cfg.CampAssault = false;
        var (w2, b2, _) = Siege(1);
        var game2 = new FakeGame();
        var calm = new Squads(cfg);
        calm.Sync(w2, game2, [Near]);
        ((Warfare)w2.GetModule("warfare")!).Ps[b2[0].Target].Phase = 3;
        calm.Sync(w2, game2, [Near]);
        Assert.Empty(game2.Gathers);
    }

    [Fact]
    public void A_camp_on_the_far_side_of_the_town_from_the_player_is_not_taken_away_and_made_again()
    {
        var (w, bands, _) = Siege(1);                                  // the besiegers stand east of the town
        var game = new FakeGame();
        var squads = new Squads(Lore.Squads());
        var west = new Vector2(-5500, 0);                              // 6.5 km from the siege line (in the ring), 9.5 km from the camp
        for (int i = 0; i < 12; i++) squads.Sync(w, game, [west]);
        Assert.Single(game.Squads);
        Assert.Equal(1, squads.CampsHandedOver);
        Assert.Equal(0, squads.GivenBackFar);
        Assert.True(bands[0].External);
    }

    static (World W, Band Band, Squads Squads, FakeGame Game) MinorSiege(float hours)
    {
        var w = new World();
        int re = w.AddFaction(MinorTheatres.Reavers, "Reavers", false, false);
        int sk = w.AddFaction(MinorTheatres.SkeletonBandits, "Skeleton Bandits", false, false);
        int iron = w.AddPlace("iron", "Iron HQ", Vector2.Zero, PlaceKind.Base, 1, sk);
        w.AddPlace("ark", "Ark", new Vector2(80000, 0), PlaceKind.Base, 1, re);
        w.AddModule(new Warfare(new WarfareConfig { Name = MinorTheatres.SouthEast.Name, SeedGarrisons = false }));
        w.StartNew();
        var b = w.FindBand(w.SpawnBand(re, 1, BandRole.Invader, new Vector2(1000, 0), MinorTheatres.SouthEast.Name))!;
        b.Target = iron;
        b.TargetPos = Vector2.Zero;
        b.State = BandState.Siege;
        b.StayUntil = 1e9;
        var cfg = Lore.Squads();
        cfg.Wars.Add(MinorTheatres.SouthEast.Name);
        cfg.Templates[MinorTheatres.Reavers] = ("reaver patrol", "reaver patrol");
        cfg.MinorCampHours = hours;
        return (w, b, new Squads(cfg), new FakeGame());
    }

    [Fact]
    public void A_raid_party_settled_short_of_the_place_it_raids_is_walked_into_it()
    {
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false);
        int fl = w.AddFaction(RaidRules.FlotsamNinjas, "Flotsam Ninjas", false, false);
        int rebirth = w.AddPlace("rebirth", "Rebirth", Vector2.Zero, PlaceKind.Resource, 2, hn);
        int safe = w.AddPlace("safe", "Flotsam Safehouse", new Vector2(8000, 0), PlaceKind.Territory, 1, fl);
        w.AddModule(new Raids(RaidRules.Config()));
        w.StartNew();
        var b = w.FindBand(w.SpawnBand(fl, safe, BandRole.Invader, new Vector2(5000, 0), RaidRules.Name))!;
        w.Send(b, rebirth, BandRole.Invader);
        var cfg = Lore.Squads();
        cfg.Wars.Add(RaidRules.Name);
        cfg.Raids.Add(RaidRules.Name);
        cfg.Templates[RaidRules.FlotsamNinjas] = ("flotsam patrol", "flotsam patrol");
        var squads = new Squads(cfg);
        var game = new FakeGame();
        squads.Sync(w, game, [Near]);
        int squad = Assert.Single(game.Squads).Key;                    // the marching party near the player is a real squad
        Assert.Empty(game.Gathers);

        game.Squads[squad] = game.Squads[squad] with { Pos = new Vector2(2200, 0) };
        b.State = BandState.Settled;                                   // "arrived", 2,200 short of the place
        b.StayUntil = 1e9;
        squads.Sync(w, game, [Near]);
        Assert.Equal(Vector2.Zero, Assert.Single(game.Gathers).At);    // walked into the place itself
        Assert.Equal(1, squads.RaidGathered);
        Assert.True(game.Squads.ContainsKey(squad));                   // and not given back while its people are in view

        w.Send(b, safe, BandRole.Invader);                             // the raid is over: it marches home, no more legs into the place
        squads.Sync(w, game, [Near]);
        Assert.Single(game.Gathers);
    }

    [Fact]
    public void A_minor_wars_siege_is_a_camp_that_walks_in_after_its_camp_time_or_at_once_at_an_undefended_place()
    {
        var (w, band, squads, game) = MinorSiege(100);
        squads.Sync(w, game, [Near]);
        var camp = Assert.Single(game.Squads).Value;                   // a minor war's siege near the player is a real camp too
        Assert.Equal(squads.Cfg.CampDistance, Vector2.Distance(camp.Pos, Vector2.Zero), 1f);
        squads.Sync(w, game, [Near]);
        Assert.Empty(game.Gathers);                                    // its camp time is not up: it stands
        Assert.Equal(0, squads.CampAssaults);

        squads.Cfg.MinorCampHours = 0;                                 // the time is up
        squads.Sync(w, game, [Near]);
        Assert.Equal(Vector2.Zero, Assert.Single(game.Gathers).At);    // into the place itself
        squads.Sync(w, game, [Near]);
        Assert.Equal(1, squads.CampAssaults);
        Assert.Equal(1, squads.MinorCampAssaults);

        var (w2, b2, squads2, game2) = MinorSiege(100);                // no defender left in the war: in at once
        squads2.Sync(w2, game2, [Near]);
        ((Warfare)w2.GetModule(MinorTheatres.SouthEast.Name)!).Ps[b2.Target].SiegeSince = 0;
        squads2.Sync(w2, game2, [Near]);
        Assert.Equal(Vector2.Zero, Assert.Single(game2.Gathers).At);
        Assert.Equal(1, squads2.MinorCampAssaults);
    }
}
