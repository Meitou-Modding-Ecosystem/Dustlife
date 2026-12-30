// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;

namespace Dustlife.Tests;

/// <summary>War plans and sieges the player can change (0.9.0).</summary>
public sealed class PlansAndSupplyTests
{
    sealed class Relations(params (int A, int B)[] hostile) : IRelations
    {
        public bool Hostile(int a, int b) => hostile.Any(h => (h.A == a && h.B == b) || (h.A == b && h.B == a));
        public bool HostileToPlayer(int faction) => false;
    }

    sealed record Setup(World W, Warfare War, int Hn, int Sk, int Stack, int Squin, Relations Rel);

    static Setup New(bool plans = true, bool supply = true, int squinBands = 0)
    {
        var w = new World();
        w.Rng.State = 5;
        int hn = w.AddFaction("hn", "Holy Nation", false, false), sk = w.AddFaction("sk", "Shek", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        int squin = w.AddPlace("squin", "Squin", new Vector2(60000, 0), PlaceKind.Base, 3, sk);
        var war = new Warfare(new WarfareConfig
        {
            SeedGarrisons = false, Sieges = true, SiegeSupply = supply, PlanDaysMin = plans ? 2 : 0, PlanDaysMax = plans ? 4 : 0,
        });
        w.AddModule(war);
        w.StartNew();
        foreach (int p in new[] { stack, squin }) war.Ps[p].NextDefense = war.Ps[p].NextPatrol = war.Ps[p].NextTargets = 1e9;
        for (int k = 0; k < squinBands; k++) w.SpawnBand(sk, squin, BandRole.Garrison, w.Places[squin].Pos, "warfare");
        return new Setup(w, war, hn, sk, stack, squin, new Relations((hn, sk)));
    }

    static void Hours(Setup s, double hours)
    {
        for (int i = 0; i < hours * 4; i++) s.W.Tick(0.25f, s.Rel);
    }

    static Band Besiege(Setup s, float patience = 0.5f)
    {
        var b = s.W.FindBand(s.W.SpawnBand(s.Sk, s.Squin, BandRole.Invader, new Vector2(900, 0), "warfare"))!;
        b.Leader[Axis.Patience] = patience;
        (b.Target, b.TargetPos) = (s.Stack, Vector2.Zero);
        s.War.OnArrive(s.W, b, s.Rel);
        return b;
    }

    static Band? Column(Setup s) => s.W.Bands.Find(b => b.Alive && b.Role == BandRole.Traveller);

    [Fact]
    public void An_attack_on_a_held_town_is_planned_days_before_it_marches()
    {
        var s = New(squinBands: 20);
        s.War.Ps[s.Squin].Targets[0] = s.Stack;
        Hours(s, 6);
        var plan = Assert.Single(s.War.OpenPlans(s.W));
        Assert.Equal((s.Squin, s.Stack, s.Sk, false), (plan.From, plan.Target, plan.Faction, plan.Known));
        Assert.DoesNotContain(s.W.Events, e => e.Key == "march");
        double due = plan.MarchAt;
        Assert.InRange(due, 48, 24 * 4 + 6);
        Hours(s, due - s.W.Now - 1);
        Assert.DoesNotContain(s.W.Events, e => e.Key == "march");
        Hours(s, 2);
        Assert.InRange(Assert.Single(s.W.Events, e => e.Key == "march").Time, due, due + 0.5);
        Assert.Equal((1, 1, 0), (s.War.Fired.PlansMade, s.War.Fired.PlansMarched, s.War.Fired.PlansCalledOff));
    }

    [Fact]
    public void A_siege_is_given_up_once_when_its_last_band_leaves()
    {
        // aaallleeeccc on 0.9.1: Stack got "siege broken" four times in a day and a half, one for each band
        var s = New(supply: false);
        var bands = new[] { Besiege(s), Besiege(s), Besiege(s) };
        for (int i = 0; i < 3; i++) bands[i].StayUntil = 10 + 10 * i;
        Hours(s, 25);
        Assert.Equal(1, bands.Count(b => b.State == BandState.Siege));
        Assert.DoesNotContain(s.W.Events, e => e.Key is "siege_end" or "siege_broken");
        Hours(s, 10);
        Assert.InRange(Assert.Single(s.W.Events, e => e.Key is "siege_end" or "siege_broken").Time, 30, 31);
        Assert.Single(s.W.Events, e => e.Key == "siege_end");
    }

    [Fact]
    public void A_siege_whose_besiegers_are_killed_is_told_as_broken_once()
    {
        var s = New(supply: false);
        var (a, b) = (Besiege(s), Besiege(s));
        Hours(s, 5);
        s.W.Kill(a);
        Hours(s, 5);
        Assert.DoesNotContain(s.W.Events, e => e.Key == "siege_broken");
        s.W.Kill(b);
        Hours(s, 5);
        var e = Assert.Single(s.W.Events, e => e.Key == "siege_broken");
        Assert.Equal((s.Hn, s.Sk, s.Stack, "The siege of Stack by Shek was broken."), (e.A, e.B, e.Place, s.W.Say(e)));
        Assert.DoesNotContain(s.W.Events, e => e.Key == "siege_end");
    }

    [Fact]
    public void TWR_is_not_told_a_siege_is_over_while_another_faction_besieges_the_town()
    {
        var s = New(supply: false);
        var b = Besiege(s);
        var end = new WorldEvent(1, 0, EventType.Rout, s.Hn, 99, s.Stack, Vector2.Zero, 1, "siege_end", ["Bayan", "Stack"]);
        Assert.Null(Dustlife.Game.WastelandLink.Map(s.W, end));
        s.W.Kill(b);
        Assert.Equal("siege-broken", Dustlife.Game.WastelandLink.Map(s.W, end)?.Kind);
    }

    [Fact]
    public void Without_plans_it_marches_the_same_day()
    {
        var s = New(plans: false, squinBands: 20);
        s.War.Ps[s.Squin].Targets[0] = s.Stack;
        Hours(s, 6);
        Assert.Contains(s.W.Events, e => e.Key == "march");
        Assert.Equal(0, s.War.Fired.PlansMade);
    }

    [Fact]
    public void The_orders_reveal_the_plan_once_and_the_map_shows_it_only_then()
    {
        var s = New(squinBands: 20);
        Assert.Null(s.War.RevealPlan(s.W));
        s.War.Ps[s.Squin].Targets[0] = s.Stack;
        Hours(s, 6);
        Assert.Empty(DustlifeView.Capture(s.W).Plans);
        Assert.NotNull(s.War.PlanForSale(s.W));
        Assert.Equal(s.Stack, s.War.RevealPlan(s.W)!.Value.Target);
        Assert.Null(s.War.PlanForSale(s.W));
        Assert.Null(s.War.RevealPlan(s.W));

        var shown = Assert.Single(DustlifeView.Capture(s.W).Plans);
        Assert.Equal(("Squin", "Stack", "Shek", "Holy Nation"), (shown.FromName, shown.TargetName, shown.FactionName, shown.HolderName));
        var mark = Assert.Single(DustlifeMapUi.Make(DustlifeView.Capture(s.W)), m => m.Label!.Contains("[ATTACK PLANNED]"));
        Assert.Contains("days", mark.Tooltip);
        Hours(s, 24 * 5);
        Assert.True(Assert.Single(s.War.TakePlanEnds()).Marched);
        Assert.Empty(s.War.TakePlanEnds());
    }

    [Fact]
    public void A_plan_whose_town_changes_sides_is_called_off()
    {
        var s = New(squinBands: 20);
        s.War.Ps[s.Squin].Targets[0] = s.Stack;
        Hours(s, 6);
        s.War.RevealPlan(s.W);
        s.W.Places[s.Stack].Owner = s.Sk;
        s.W.SpawnBand(s.Sk, s.Stack, BandRole.Garrison, Vector2.Zero, "warfare");
        Hours(s, 1);
        Assert.Empty(s.War.OpenPlans(s.W));
        Assert.False(Assert.Single(s.War.TakePlanEnds()).Marched);
    }

    [Fact]
    public void A_column_that_arrives_lets_the_besiegers_stay_and_is_no_loss()
    {
        var s = New();
        var b = Besiege(s);
        double stay = b.StayUntil;
        Hours(s, 25);
        var c = Column(s)!;
        Assert.Equal((s.Stack, s.Squin), (c.Target, c.Home));
        Hours(s, 14);                                                      // 60,000 units at 3,000 an hour is 20 h: still on the road
        Assert.NotNull(Column(s));
        Hours(s, 8);
        Assert.Null(Column(s));
        Assert.Equal(stay + s.War.Cfg.SupplyStayHours, b.StayUntil, 3);
        Assert.Equal((1, 1, 0), (s.War.Fired.ColumnsSent, s.War.Fired.ColumnsIn, s.War.Fired.ColumnsLost));
        Assert.Equal(0, s.W.Factions[s.Sk].Lost);
    }

    [Fact]
    public void Losing_the_columns_ends_the_siege_early()
    {
        var s = New();
        var b = Besiege(s, 1f);                                            // ten days of patience
        Hours(s, 26);
        double left = b.StayUntil - s.W.Now;
        s.W.Kill(Column(s)!);
        Hours(s, 0.25);
        Assert.InRange(b.StayUntil - s.W.Now, left * 0.4 - 1, left * 0.4);
        Assert.Contains(s.W.Events, e => e.Key == "supply_lost");
        Hours(s, 49);
        s.W.Kill(Column(s)!);
        Hours(s, 1.5);                                                     // the second loss: they go
        Assert.Contains(s.W.Events, e => e.Key == "siege_end");
        Assert.True(s.W.Now < 24 * 4, "a ten-day siege ended within four");
    }

    [Fact]
    public void Food_sold_in_a_besieged_town_makes_it_hold_and_bought_food_undoes_it()
    {
        var s = New();
        Assert.Equal(0, s.War.Feed(s.W, s.Stack, 5000));                   // no siege: nothing to feed
        Besiege(s, 1f);
        Hours(s, 0.5);
        var p = s.War.Ps[s.Stack];
        double end = p.Endurance;
        int men = 10 * s.W.Places[s.Stack].Cap;
        Assert.Equal(24, s.War.Feed(s.W, s.Stack, men * 20), 6);           // a day's rations for everyone
        Assert.Equal(end + 24, p.Endurance, 6);
        Assert.Equal(-24, s.War.Feed(s.W, s.Stack, -men * 20), 6);
        Assert.Equal(end, p.Endurance, 6);
        Assert.Equal(240, s.War.Feed(s.W, s.Stack, 1e9), 6);               // no more than ten days
        Assert.Equal(0, s.War.Feed(s.W, s.Stack, 1e9), 6);
        Assert.Equal(0, s.War.Feed(s.W, s.Stack, double.NaN));
    }

    [Fact]
    public void Food_sets_a_starving_town_back_on_its_feet()
    {
        var s = New(supply: true);
        s.War.Cfg.SupplyMaxColumns = 0;
        Besiege(s, 1f);
        Hours(s, 24 * 5 + 2);                                              // half of the ten days
        Assert.Equal(2, s.War.Ps[s.Stack].Phase);
        s.War.Feed(s.W, s.Stack, 1e9);
        Assert.Equal(1, s.War.Ps[s.Stack].Phase);
    }

    [Fact]
    public void A_save_keeps_plans_and_siege_supply()
    {
        var s = New(squinBands: 20);
        s.War.Ps[s.Squin].Targets[0] = s.Stack;
        Hours(s, 6);
        s.War.RevealPlan(s.W);
        Besiege(s);
        s.War.Ps[s.Squin].Phase = 0;
        Hours(s, 26);
        s.War.Feed(s.W, s.Stack, 500);
        using var ms = new MemoryStream();
        WorldSave.Write(s.W, ms);
        ms.Position = 0;
        var t = New();
        WorldSave.Read(t.W, ms);
        foreach (int i in new[] { s.Stack, s.Squin })
        {
            var (a, b) = (s.War.Ps[i], t.War.Ps[i]);
            Assert.Equal((a.PlanTarget, a.PlanMarchAt, a.PlanKnown, a.Column, a.NextColumn, a.ColumnsIn, a.ColumnsLost, a.Fed),
                (b.PlanTarget, b.PlanMarchAt, b.PlanKnown, b.Column, b.NextColumn, b.ColumnsIn, b.ColumnsLost, b.Fed));
        }

        Assert.True(t.War.Ps[s.Squin].PlanKnown);
        Assert.NotEqual(0, t.War.Ps[s.Stack].Column);
        for (int i = 0; i < 200; i++) { s.W.Tick(0.25f, s.Rel); t.W.Tick(0.25f, t.Rel); }
        Assert.Equal(s.W.Rng.State, t.W.Rng.State);                        // the loaded war goes on exactly as the saved one
    }

    sealed class FakeGame : ISquadHost
    {
        public bool IsLoaded, Held = true, Removed;
        public string Template = "";
        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag) { Template = template; return 7; }
        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => Removed ? null : (false, 4, new Vector2(30000, 0));
        public IEnumerable<(int Squad, string Tag)> Tagged() => [];
        public bool CanGiveBack => true;
        public bool GiveBack(int squad) => Removed = true;
        public bool Loaded(int squad) => IsLoaded;
        public void SetHeld(int squad, bool held) => Held = held;
        public int Marches, Sends;
        public bool March(int squad, Vector2 goal) => ++Marches > 0;
        void ISquadHost.Send(int squad, Vector2 goal) => Sends++;
    }

    [Fact]
    public void A_squad_in_view_is_walked_to_its_goal_and_sent_again_once_out_of_view()
    {
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false), sk = w.AddFaction(Lore.Shek, "Shek", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
        w.StartNew();
        w.Send(w.FindBand(w.SpawnBand(sk, -1, BandRole.Traveller, new Vector2(30000, 0), "warfare"))!, stack, BandRole.Traveller);
        var game = new FakeGame { IsLoaded = false };
        var squads = new Squads(Lore.Squads());
        void Sync() => squads.Sync(w, game, [new Vector2(30000, 5000)]);
        Sync();
        Sync();
        int sends = game.Sends;
        game.IsLoaded = true;
        for (int i = 0; i < 3; i++) Sync();
        Assert.Equal((3, sends), (game.Marches, game.Sends));
        game.IsLoaded = false;
        Sync();
        Sync();
        Assert.Equal((3, sends + 1), (game.Marches, game.Sends));
    }

    sealed class FightHost : ISquadHost
    {
        public bool InFight, IsLoaded = true, Ordered;
        public int Marches;
        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag) => 7;
        public void Send(int squad, Vector2 goal) { }
        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => (false, 4, new Vector2(30000, 0));
        public IEnumerable<(int Squad, string Tag)> Tagged() => [];
        public bool Loaded(int squad) => IsLoaded;
        public bool March(int squad, Vector2 goal) { Marches++; return Ordered = true; }
        public bool Fighting(int squad) => InFight;
        public bool Guarding;
        public void Defend(int squad) => (Ordered, Guarding) = (false, true);
        public void StandDown(int squad) => Ordered = Guarding = false;
    }

    [Fact]
    public void An_attacked_squad_loses_its_walking_orders_and_walks_on_once_it_is_calm()
    {
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false), sk = w.AddFaction(Lore.Shek, "Shek", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
        w.StartNew();
        w.Send(w.FindBand(w.SpawnBand(sk, -1, BandRole.Traveller, new Vector2(30000, 0), "warfare"))!, stack, BandRole.Traveller);
        var game = new FightHost();
        var squads = new Squads(Lore.Squads());
        void Sync() => squads.Sync(w, game, [new Vector2(30000, 5000)]);
        Sync();
        Sync();
        Assert.True(game.Ordered);
        int before = game.Marches;
        squads.Steer(w, game);
        Assert.True(game.Ordered);                                          // nobody fights: the order stays
        Assert.Equal((before + 1, 1L), (game.Marches, squads.Renewed));     // and is given again, so a patrol of the squad's own cannot undo it

        game.InFight = true;
        squads.Steer(w, game);
        Assert.Equal((false, true), (game.Ordered, game.Guarding));
        Assert.Equal(1, squads.StoodDown);
        int marches = game.Marches;
        game.InFight = false;                                               // a gap in the fight, shorter than the calm
        for (int i = 0; i < Squads.CalmSteers - 1; i++) squads.Steer(w, game);
        Sync();                                                             // a sync in the gap sends nobody off either
        game.InFight = true;
        squads.Steer(w, game);
        Assert.Equal((marches, false, 1L), (game.Marches, game.Ordered, squads.StoodDown));

        game.InFight = false;
        for (int i = 0; i < Squads.CalmSteers; i++) squads.Steer(w, game);
        Assert.False(game.Guarding);
        Assert.Equal((marches + 1, true), (game.Marches, game.Ordered));    // calm: it walks on without waiting for the next sync
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_column_near_the_player_is_a_real_squad_and_leaves_the_game_when_it_has_delivered(bool seen)
    {
        var w = new World();
        int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false), sk = w.AddFaction(Lore.Shek, "Shek", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
        w.StartNew();
        var c = w.FindBand(w.SpawnBand(sk, -1, BandRole.Traveller, new Vector2(30000, 0), "warfare"))!;
        w.Send(c, stack, BandRole.Traveller);
        var game = new FakeGame { IsLoaded = seen };
        var squads = new Squads(Lore.Squads());
        squads.Sync(w, game, [new Vector2(30000, 5000)]);
        Assert.Equal(Lore.Squads().Templates[Lore.Shek].Patrol, game.Template);
        w.Disband(c);
        w.Bands.Remove(c);
        squads.Sync(w, game, [new Vector2(30000, 5000)]);
        Assert.Empty(squads.SquadOf);
        Assert.Equal((1, 0), (squads.Dismissed, squads.LostWithSquad));
        if (seen) Assert.False(game.Held || game.Removed);                 // in view: it walks on as an ordinary squad
        else Assert.True(game.Removed);
    }
}
