// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using System.Reflection;
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Tests;

/// <summary>
/// Regression tests for Warfare's bucketed settled bands: bands killed or marched off mid-PostTick must not be counted
/// as settled at a later place (or at their own place after Starve/Reinforce changed them).
/// </summary>
public sealed class WarfareSettledBucketTests
{
    sealed class Relations : IRelations
    {
        public bool Hostile(int a, int b) => a != b;
        public bool HostileToPlayer(int faction) => false;
    }

    [Fact]
    public void PostTick_starvation_killing_the_last_defender_does_not_reset_SiegeSince()
    {
        var w = new World();
        w.Rng.State = 7;
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int sk = w.AddFaction("sk", "Shek", false, false);
        int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 10, hn);
        var cfg = new WarfareConfig { SeedGarrisons = false, Sieges = true, SiegeSupply = false, StarveLossPerDay = 100f };
        var war = new Warfare(cfg);
        w.AddModule(war);
        w.StartNew();

        var guard = w.FindBand(w.SpawnBand(hn, stack, BandRole.Garrison, Vector2.Zero, "warfare"))!;
        guard.Size = guard.SizeMax = 2;
        var besieger = w.FindBand(w.SpawnBand(sk, -1, BandRole.Invader, new Vector2(1000, 0), "warfare"))!;
        besieger.State = BandState.Siege;
        besieger.Target = stack;

        var s = war.Ps[stack];
        s.Invested = w.Now;
        s.Endurance = 240;                     // t = 0 < Endurance: SiegeClock leaves Phase at 2
        s.Phase = 2;                           // starving, not yet ready to fall: the home guard still holds
        s.SiegeSince = 50;

        war.PostTick(w, 1f, new Relations());

        Assert.False(guard.Alive);                                   // Starve() killed the last defender inside PostTick
        Assert.Equal(BandState.Dead, guard.State);
        Assert.True(besieger.Alive);
        Assert.Equal(2, s.Phase);
        Assert.Equal(50.0, s.SiegeSince);                            // a dead band must not trigger the holder-keeps-it reset
        Assert.Equal(hn, w.Places[stack].Owner);                     // phase 2 < 3: the home guard is not overrun yet either
        Assert.Equal(0, war.Fired.Overrun);
    }

    [Fact]
    public void PostTick_does_not_count_garrisons_moved_out_by_Reinforce_at_a_later_place()
    {
        var w = new World();
        w.Rng.State = 11;
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int sk = w.AddFaction("sk", "Shek", false, false);
        int outpost = w.AddPlace("outpost", "Outpost", Vector2.Zero, PlaceKind.Territory, 1, hn, real: false);
        int home = w.AddPlace("home", "Home Base", new Vector2(50000, 0), PlaceKind.Base, 10, sk, real: false);
        w.Places[home].Cap = 0;                                      // every spare garrison at home can be sent

        var cfg = new WarfareConfig { SeedGarrisons = false, Sieges = false, ClaimsHold = false, HoldHours = 24, HoldReinforce = 5 };
        var war = new Warfare(cfg);
        w.AddModule(war);
        w.StartNew();

        var taker = w.FindBand(w.SpawnBand(sk, outpost, BandRole.Garrison, Vector2.Zero, "warfare"))!;
        var sent = new List<Band>();
        for (int i = 0; i < 2; i++)
            sent.Add(w.FindBand(w.SpawnBand(sk, home, BandRole.Garrison, w.Places[home].Pos, "warfare"))!);

        war.PostTick(w, 0.25f, new Relations());

        Assert.Equal(2, war.Fired.Reinforced);                       // Reinforce marched both home guards to the taken place
        Assert.All(sent, b => Assert.Equal(BandState.Moving, b.State));
        Assert.All(sent, b => Assert.Equal(outpost, b.Target));
        Assert.All(sent, b => Assert.True(Vector2.DistanceSquared(b.Pos, w.Places[home].Pos) < w.Cfg.PlaceRadius * w.Cfg.PlaceRadius));
        Assert.True(taker.Alive);
        Assert.Equal(sk, w.Places[outpost].Owner);                   // outpost taken by Shek
        Assert.Equal(-1, w.Places[home].Owner);                      // no settled band of its owner is left at home
    }

    [Fact]
    public void CollectSettled_skips_bands_that_died_or_stopped_being_settled_after_bucketing()
    {
        var w = new World();
        w.Rng.State = 3;
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        var war = new Warfare(new WarfareConfig { SeedGarrisons = false });
        w.AddModule(war);
        w.StartNew();

        var b1 = w.FindBand(w.SpawnBand(hn, -1, BandRole.Garrison, Vector2.Zero, "warfare"))!;
        var b2 = w.FindBand(w.SpawnBand(hn, -1, BandRole.Garrison, Vector2.Zero, "warfare"))!;
        var b3 = w.FindBand(w.SpawnBand(hn, -1, BandRole.Garrison, Vector2.Zero, "warfare"))!;
        b1.Pos = new Vector2(0, 0);
        b2.Pos = new Vector2(100, 0);
        b3.Pos = new Vector2(200, 0);
        b1.State = b2.State = b3.State = BandState.Settled;

        // Fills _settledBandsBuf (sorted by Pos.X) with w.Places empty; bands are then mutated after bucketing.
        war.PostTick(w, 0.25f, new Relations());

        w.Kill(b1);                                                  // dead after bucketing (Pos unchanged)
        b2.State = BandState.Moving;                                 // marched off after bucketing (Pos unchanged)

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var collect = typeof(Warfare).GetMethod("CollectSettled", flags)!;
        collect.Invoke(war, [Vector2.Zero, 1000f, 1_000_000f]);
        var here = (List<Band>)typeof(Warfare).GetField("_hereBuf", flags)!.GetValue(war)!;

        Assert.Single(here);
        Assert.Same(b3, here[0]);
    }
}
