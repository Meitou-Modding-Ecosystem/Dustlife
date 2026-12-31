// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

/// <summary>The visible siege camp (<see cref="CampSites"/>) and the besiegers' stop and search (<see cref="Blockade"/>), on fake hosts.</summary>
[Collection("blockade talk")]
public class BlockadeTests
{
    sealed class Relations : IRelations
    {
        public bool Hostile(int a, int b) => a != b;
        public bool HostileToPlayer(int faction) => false;
    }

    sealed class FakeGame : ISquadHost
    {
        public readonly Dictionary<int, (string Tag, Vector2 Pos)> Squads = [];
        int _next = 100;
        public bool CanGiveBack => true;
        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag) { Squads[_next] = (tag, at); return _next++; }
        public void Send(int squad, Vector2 goal) { }
        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => Squads.TryGetValue(squad, out var s) ? (false, 8, s.Pos) : null;
        public IEnumerable<(int Squad, string Tag)> Tagged() => Squads.Select(x => (x.Key, x.Value.Tag));
        public bool GiveBack(int squad) => Squads.Remove(squad);
    }

    sealed class FakeCamps : ICampHost
    {
        public readonly Dictionary<int, (Vector2 At, int Faction, bool Large)> Up = [];
        public int Pieces = 5;
        public int Stand(int key, Vector2 at, Vector2 town, int faction, bool large)
        {
            if (Pieces > 0) Up[key] = (at, faction, large);
            return Pieces;
        }

        public void Fold(int key) => Up.Remove(key);
    }

    sealed class FakeBlockade : IBlockadeHost
    {
        public List<Carrier> People = [];
        public readonly List<string> Said = [];
        public int Challenges, Attacks, Taken;
        public bool Leader = true;
        public IReadOnlyList<Carrier> Carriers(Vector2 at, float radius) => People.Where(p => p.Food > 0 && Vector2.Distance(p.Pos, at) <= radius).ToList();
        public long Challenge(int squad, long carrier, string line)
        {
            if (!Leader) return -1;
            Challenges++;
            Said.Add(line);
            return 7;
        }

        public int TakeFood(int squad, Vector2 at, float radius)
        {
            int n = People.Where(p => Vector2.Distance(p.Pos, at) <= radius).Sum(p => p.Food);
            People = People.Select(p => Vector2.Distance(p.Pos, at) <= radius ? p with { Food = 0 } : p).ToList();
            Taken += n;
            return n;
        }

        public void Attack(int squad, Vector2 at, float radius, string line) { Attacks++; Said.Add(line); }
        public void Say(int squad, string line) => Said.Add(line);
    }

    static readonly Vector2 Near = new(5000, 4000);

    /// <summary>Stack held by the Holy Nation, <paramref name="n"/> Shek bands besieging it, all of them real camps near the player.</summary>
    static (World W, Squads Squads, List<Band> Bands) Camps(int n)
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

        var cfg = Lore.Squads();
        var squads = new Squads(cfg);
        var game = new FakeGame();
        for (int i = 0; i < n + 1; i++) squads.Sync(w, game, [Near]);
        Assert.Equal(n, squads.Camps.Count);
        return (w, squads, bands);
    }

    sealed class FakeFight : ILiveSiegeHost
    {
        public int Defenders = 20, Attackers = 8;
        public int Standing(int faction, Vector2 at, float radius) => Defenders;
        public int StandingOf(int squad, Vector2 at, float radius) => Attackers;
    }

    [Fact]
    public void A_town_ready_to_fall_near_the_player_waits_for_the_fight_and_falls_when_the_attackers_win_it()
    {
        var (w, squads, bands) = Camps(1);
        var war = (Warfare)w.GetModule("warfare")!;
        int stack = bands[0].Target;
        var guard = w.FindBand(w.SpawnBand(w.Places[stack].Owner, 1, BandRole.Garrison, Vector2.Zero, "warfare"))!;
        guard.Home = stack;
        w.PlayerPos.Add(new Vector2(500, 0));
        var live = new LiveSiege();
        var host = new FakeFight();

        live.Step(w, squads, host);                                              // the siege is young: nothing waits
        Assert.False(war.Ps[stack].LiveHold);
        Assert.Equal(0, live.Began);

        war.Ps[stack].Phase = 3;
        live.Step(w, squads, host);                                              // ready to fall: the fall waits, the defenders hold
        Assert.True(war.Ps[stack].LiveHold);
        Assert.Equal([stack], live.JustBegan);
        Assert.True(guard.Alive);

        host.Defenders = 3;                                                      // 8 attackers standing against 3: twice running
        live.Step(w, squads, host);
        Assert.True(guard.Alive);
        live.Step(w, squads, host);
        Assert.Equal([stack], live.JustWon);
        Assert.False(war.Ps[stack].LiveHold);
        Assert.False(guard.Alive);                                               // nowhere else to go: the garrison is lost
        Assert.Equal(1, war.Fired.LiveWon);
    }

    [Fact]
    public void Far_from_the_player_or_after_twelve_hours_the_wars_own_rule_decides()
    {
        var (w, squads, bands) = Camps(1);
        var war = (Warfare)w.GetModule("warfare")!;
        int stack = bands[0].Target;
        war.Ps[stack].Phase = 3;
        var live = new LiveSiege();
        var host = new FakeFight();
        w.PlayerPos.Add(new Vector2(50000, 0));
        live.Step(w, squads, host);
        Assert.False(war.Ps[stack].LiveHold);                                    // nobody there to see it

        w.PlayerPos.Clear();
        w.PlayerPos.Add(new Vector2(500, 0));
        var slow = new LiveSiege { MaxHours = 0 };
        slow.Step(w, squads, host);
        Assert.True(war.Ps[stack].LiveHold);
        w.Advance(1, new Relations());
        slow.Step(w, squads, host);
        Assert.False(war.Ps[stack].LiveHold);
        Assert.Equal(1, slow.TimedOut);
    }

    static string Text(string key) => key;
    static string Format(string key, string town) => key.Replace("{1}", town);

    [Fact]
    public void A_camp_goes_up_with_the_first_band_grows_with_the_second_and_comes_down_when_the_siege_ends()
    {
        var (w, squads, bands) = Camps(1);
        var host = new FakeCamps();
        var sites = new CampSites();
        sites.Sync(w, squads, host);
        int key = CampSites.Key(bands[0].Target);
        Assert.True(key <= CampSites.KeyBase);                                   // never a nest's or a town's own key
        Assert.False(host.Up[key].Large);
        Assert.Equal(bands[0].Faction, host.Up[key].Faction);
        Assert.Equal(1, sites.Stood);

        var (w2, squads2, bands2) = Camps(2);
        var host2 = new FakeCamps();
        var sites2 = new CampSites();
        sites2.Sync(w2, squads2, host2);
        Assert.True(host2.Up[CampSites.Key(bands2[0].Target)].Large);            // two bands: the big camp

        bands[0].State = BandState.Retreat;                                      // the siege is over
        sites.Sync(w, squads, host);
        Assert.Empty(host.Up);
        Assert.Equal(1, sites.Folded);
    }

    [Fact]
    public void A_camp_on_ground_that_is_not_loaded_is_asked_for_again_later_and_a_game_without_the_calls_is_left_alone()
    {
        var (w, squads, _) = Camps(1);
        var host = new FakeCamps { Pieces = 0 };
        var sites = new CampSites();
        sites.Sync(w, squads, host);
        Assert.Equal(0, sites.Count);
        Assert.Equal(1, sites.NoGround);
        host.Pieces = 4;
        sites.Sync(w, squads, host);                                             // too soon: not asked
        Assert.Equal(0, sites.Count);
        for (int i = 0; i < CampSites.RetrySyncs; i++) sites.Sync(w, squads, host);
        Assert.Equal(1, sites.Count);

        var dead = new CampSites();
        dead.Sync(w, squads, new FakeCamps { Pieces = -1 });
        Assert.True(dead.Unsupported);
    }

    [Fact]
    public void Food_near_a_camp_is_challenged_and_handing_it_over_ends_it()
    {
        BlockadeTalk.Clear();
        var (w, squads, bands) = Camps(1);
        var at = squads.CampAt(bands[0].Id) ?? Squads.CampPoint(Vector2.Zero, bands[0].Pos, squads.Cfg.CampDistance);
        var host = new FakeBlockade { People = [new Carrier(1, at + new Vector2(100, 0), 6), new Carrier(2, at + new Vector2(200, 0), 0)] };
        var blockade = new Blockade();
        blockade.Step(w, squads, host, _ => false, Text, Format);
        Assert.Equal(1, host.Challenges);
        Assert.Contains("Stack", host.Said[0]);
        Assert.True(BlockadeTalk.Open.ContainsKey(7));                           // the window may offer the two answers to that leader

        BlockadeTalk.Answer(bands[0].Target, true);
        blockade.Step(w, squads, host, _ => false, Text, Format);
        Assert.Equal(6, host.Taken);
        Assert.Equal(0, host.Attacks);
        Assert.Equal(1, blockade.HandedOver);
        Assert.Empty(BlockadeTalk.Open);

        host.People = [new Carrier(1, at, 3)];                                   // more food at once: they are left alone for a while
        blockade.Step(w, squads, host, _ => false, Text, Format);
        Assert.Equal(1, host.Challenges);
    }

    [Fact]
    public void Refusing_or_giving_no_answer_is_a_fight_and_walking_away_is_not()
    {
        BlockadeTalk.Clear();
        var (w, squads, bands) = Camps(1);
        var at = squads.CampAt(bands[0].Id) ?? Squads.CampPoint(Vector2.Zero, bands[0].Pos, squads.Cfg.CampDistance);
        var host = new FakeBlockade { People = [new Carrier(1, at, 6)] };
        var blockade = new Blockade { CooldownHours = 0, WalkedOffHours = 0 };
        blockade.Step(w, squads, host, _ => false, Text, Format);
        BlockadeTalk.Answer(bands[0].Target, false);
        blockade.Step(w, squads, host, _ => false, Text, Format);
        Assert.Equal(1, host.Attacks);
        Assert.Equal(1, blockade.Refused);
        Assert.Equal(0, host.Taken);

        var walk = new Blockade { CooldownHours = 0, WalkedOffHours = 0 };
        var host2 = new FakeBlockade { People = [new Carrier(1, at, 6)] };
        walk.Step(w, squads, host2, _ => false, Text, Format);
        host2.People = [new Carrier(1, at + new Vector2(5000, 0), 6)];           // they walked off with it
        walk.Step(w, squads, host2, _ => false, Text, Format);
        Assert.Equal(0, host2.Attacks);
        Assert.Equal(1, walk.WalkedOff);

        var late = new Blockade { GraceHours = 0 };
        var host3 = new FakeBlockade { People = [new Carrier(1, at, 6)] };
        late.Step(w, squads, host3, _ => false, Text, Format);
        late.Step(w, squads, host3, _ => false, Text, Format);                   // still standing there with it
        Assert.Equal(1, host3.Attacks);
        Assert.Equal(1, late.Ignored);
    }

    [Fact]
    public void An_enemy_camp_does_not_talk_and_a_camp_with_nobody_able_stops_no_one()
    {
        BlockadeTalk.Clear();
        var (w, squads, bands) = Camps(1);
        var at = squads.CampAt(bands[0].Id) ?? Squads.CampPoint(Vector2.Zero, bands[0].Pos, squads.Cfg.CampDistance);
        var host = new FakeBlockade { People = [new Carrier(1, at, 6)] };
        var blockade = new Blockade();
        blockade.Step(w, squads, host, _ => true, Text, Format);                 // already at war with the player: the game's own hostility does it
        Assert.Equal(0, host.Challenges);
        host.Leader = false;
        blockade.Step(w, squads, host, _ => false, Text, Format);
        Assert.Equal(1, blockade.NoLeader);
        Assert.Equal(0, blockade.Open);
    }
}

[CollectionDefinition("blockade talk", DisableParallelization = true)]
public class BlockadeTalkCollection;

public class CampLayoutTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(-0.6f, 0.8f)]
    [InlineData(0.3f, -0.95f)]
    public void A_piece_is_turned_so_its_own_axis_points_where_it_should(float x, float z)
    {
        var want = Vector2.Normalize(new Vector2(x, z));
        foreach (var axis in new[] { Vector2.UnitX, Vector2.UnitY })
        {
            var turned = Vector3.Transform(new Vector3(axis.X, 0, axis.Y), CampLayout.Facing(axis, want));
            Assert.True(Vector2.Distance(new Vector2(turned.X, turned.Z), want) < 1e-3f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_fence_rings_the_camp_and_opens_toward_the_town_with_everything_else_inside(bool large)
    {
        var centre = new Vector2(4000, -2500);
        var town = centre + new Vector2(-3000, 1800);
        var front = Vector2.Normalize(town - centre);
        var pieces = CampLayout.Build(large, centre, town);
        float radius = large ? CampLayout.LargeRadius : CampLayout.SmallRadius;
        var fence = pieces.Where(p => p.Record is CampLayout.Fence or CampLayout.FenceB or CampLayout.FenceC).ToList();
        Assert.True(fence.Count >= (large ? 16 : 8));
        Assert.All(fence, f => Assert.Equal(radius, Vector2.Distance(f.At, centre), 1f));
        Assert.DoesNotContain(fence, f => Vector2.Dot(Vector2.Normalize(f.At - centre), front) > 0.97f);      // the opening looks to the town
        Assert.Contains(fence, f => Vector2.Dot(Vector2.Normalize(f.At - centre), front) < -0.9f);            // and the back is shut
        foreach (var f in fence)                                                                              // each piece lies along the ring
        {
            var along = Vector3.Transform(Vector3.UnitX, f.Rotation);
            Assert.True(MathF.Abs(Vector2.Dot(new Vector2(along.X, along.Z), Vector2.Normalize(f.At - centre))) < 0.01f);
        }

        var inside = pieces.Where(p => p.Record is CampLayout.SmallTent or CampLayout.MediumTent or CampLayout.CommandTent or CampLayout.Campfire
            or CampLayout.CampBed or CampLayout.Barrel or CampLayout.Crate).ToList();
        Assert.All(inside, p => Assert.True(Vector2.Distance(p.At, centre) < radius - 30));
        Assert.Contains(pieces, p => p.Record == CampLayout.Campfire);
        Assert.Contains(pieces, p => p.Record == CampLayout.Barrel);
        Assert.Equal(large ? 3 : 2, pieces.Count(p => p.Record == CampLayout.SmallTent));
        Assert.Equal(large ? 2 : 0, pieces.Count(p => p.Record == CampLayout.WallShort));
        Assert.Equal(large, pieces.Any(p => p.Record == CampLayout.CommandTent));
        for (int i = 0; i < pieces.Count; i++)                                                                // nothing stands on the same spot
            for (int j = i + 1; j < pieces.Count; j++) Assert.True(Vector2.Distance(pieces[i].At, pieces[j].At) > 6, $"{pieces[i].Record} and {pieces[j].Record}");
    }
}
