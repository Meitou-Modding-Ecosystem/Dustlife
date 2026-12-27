// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

public class SwampTheatreTests
{
    sealed class Peace : IRelations
    {
        public bool Hostile(int a, int b) => false;
        public bool HostileToPlayer(int faction) => false;
    }

    static World Swamp(out int hn)
    {
        var w = new World();
        hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false);
        int sw = w.AddFaction(SwampTheatre.Swampers, "Swampers", false, false);
        int ho = w.AddFaction(SwampTheatre.Hounds, "Hounds", false, false);
        int sr = w.AddFaction(SwampTheatre.StoneRats, "Stone Rats", false, false);
        w.AddPlace("rot", "Rot", new Vector2(-40500, 30600), PlaceKind.Resource, 2, ho);
        w.AddPlace("srv", "Stone Rat Village", new Vector2(-44300, 62500), PlaceKind.Resource, 2, sr);
        w.AddPlace("sv", "Swamp Village", new Vector2(-53100, 52900), PlaceKind.Resource, 2, sw);
        w.AddPlace("shark", "Shark", new Vector2(-47000, 48100), PlaceKind.Base, 3, sw);
        w.AddPlace("far", "Rot", new Vector2(90000, 90000), PlaceKind.Resource, 2, hn);          // a namesake outside the circle
        w.AddPlace("hnb", "Blister Hill", new Vector2(-20000, 49300), PlaceKind.Base, 3, hn);     // just outside, 27 km from the centre
        return w;
    }

    [Fact]
    public void Turf_is_set_inside_the_circle_only_and_Shark_is_left_alone()
    {
        var w = Swamp(out int hn);
        Assert.Equal(3, SwampTheatre.Apply(w));
        var rot = w.Places[w.FindPlace("rot")];
        Assert.Equal(PlaceKind.Base, rot.Kind);
        Assert.Equal(w.FindFaction(SwampTheatre.Hounds), rot.Owner);
        Assert.Equal(-1, w.Places[w.FindPlace("sv")].Owner);                                       // open ground
        Assert.Equal(PlaceKind.Territory, w.Places[w.FindPlace("sv")].Kind);
        var shark = w.Places[w.FindPlace("shark")];
        Assert.Equal((PlaceKind.Base, w.FindFaction(SwampTheatre.Swampers)), (shark.Kind, shark.Owner));
        var far = w.Places[w.FindPlace("far")];
        Assert.Equal((PlaceKind.Resource, hn), (far.Kind, far.Owner));
    }

    [Fact]
    public void The_clans_are_enemies_only_while_the_war_is_on_and_nobody_else_changes()
    {
        var w = Swamp(out int hn);
        bool hot = false;
        var rel = new SwampRelations(new Peace(), w, () => hot);
        int ho = w.FindFaction(SwampTheatre.Hounds), sr = w.FindFaction(SwampTheatre.StoneRats), sw = w.FindFaction(SwampTheatre.Swampers);
        Assert.False(rel.Hostile(ho, sr));
        hot = true;
        Assert.True(rel.Hostile(ho, sr));
        Assert.True(rel.Hostile(sr, ho));
        Assert.False(rel.Hostile(ho, ho));
        Assert.False(rel.Hostile(ho, sw));
        Assert.False(rel.Hostile(ho, hn));
    }

    [Fact]
    public void The_gang_war_moves_turf_and_the_main_war_never_takes_Swamp_ground()
    {
        var w = Swamp(out int hn);
        SwampTheatre.Apply(w);
        var main = new WarfareConfig { FactionKeys = [Lore.HolyNation] };
        main.LeaveOut.Add((SwampTheatre.Center, SwampTheatre.Radius));
        w.AddModule(new Warfare(main));
        w.AddModule(new Warfare(SwampTheatre.War(24)));
        var rel = new SwampRelations(new Peace(), w, () => true);
        w.StartNew();
        int sv = w.FindPlace("sv");
        bool moved = false;
        for (int h = 1; h <= 24 * 60; h++)
        {
            w.Advance(h, rel);
            moved |= w.Places.Any(p => p.Id != sv && p.Owner != p.OrigOwner) || w.Places[sv].Owner >= 0;
            Assert.DoesNotContain(w.Places, p => p.Owner == hn && Vector2.Distance(p.Pos, SwampTheatre.Center) <= SwampTheatre.Radius);
        }

        var turf = w.Places.Where(p => Vector2.Distance(p.Pos, SwampTheatre.Center) <= SwampTheatre.Radius).ToList();
        Assert.DoesNotContain(turf, p => p.Owner == hn);
        Assert.True(moved);                                                                        // a rule that never fires is a failed test
        Assert.Equal(w.FindFaction(SwampTheatre.Swampers), w.Places[w.FindPlace("shark")].Owner);         // Shark is the game's
        Assert.Contains(w.Bands, b => b.Alive && b.Owner == SwampTheatre.Name);
        Assert.Equal(0, w.Repairs);
    }

    [Fact]
    public void Before_the_trigger_the_clans_take_no_part_and_the_state_survives_a_save()
    {
        var w = Swamp(out _);
        SwampTheatre.Apply(w);
        var state = new SwampState();
        w.AddModule(state);
        state.Sync(w);
        w.AddModule(new Warfare(SwampTheatre.War(SwampTheatre.Pace)));
        var rel = new SwampRelations(new Peace(), w, () => state.Hot);
        w.StartNew();
        for (int h = 1; h <= 24 * 30; h++) w.Advance(h, rel);
        Assert.DoesNotContain(w.Bands, b => b.Alive && b.Owner == SwampTheatre.Name);              // peace: no crews at all
        Assert.All(w.Places, p => Assert.Equal(p.OrigOwner, p.Owner));

        Assert.True(state.Set(w, true));
        Assert.False(state.Set(w, true));                                                          // once
        for (int h = 24 * 30 + 1; h <= 24 * 60; h++) w.Advance(h, rel);
        Assert.Contains(w.Bands, b => b.Alive && b.Owner == SwampTheatre.Name);
        Assert.Equal((1L, 0L), (state.Began, state.Ended));

        var ms = new MemoryStream();
        WorldSave.Write(w, ms);
        var w2 = Swamp(out _);
        SwampTheatre.Apply(w2);
        var state2 = new SwampState();
        w2.AddModule(state2);
        w2.AddModule(new Warfare(SwampTheatre.War(SwampTheatre.Pace)));
        ms.Position = 0;
        WorldSave.Read(w2, ms);
        Assert.True(state2.Hot && state2.Loaded);
        Assert.Equal(state.Since, state2.Since);
    }
}
