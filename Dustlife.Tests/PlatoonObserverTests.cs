// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace Dustlife.Tests;

[Collection("api")]
public sealed class PlatoonObserverTests
{
    sealed class FakeSquadHost : ISquadHost
    {
        public int NextId = 10;
        public readonly Dictionary<int, (bool Dead, int Size, Vector2 Pos, bool Loaded, string Tag)> Platoons = [];
        public readonly List<int> Despawned = [];

        public bool CanGiveBack => true;

        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag)
        {
            int id = NextId++;
            Platoons[id] = (false, 8, at, false, tag);
            return id;
        }

        public void Send(int squad, Vector2 goal) { }

        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) =>
            Platoons.TryGetValue(squad, out var p) ? (p.Dead, p.Size, p.Pos) : null;

        public IEnumerable<(int Squad, string Tag)> Tagged() =>
            Platoons.Select(kv => (kv.Key, kv.Value.Tag));

        public bool Loaded(int squad) => Platoons.TryGetValue(squad, out var p) && p.Loaded;

        public bool GiveBack(int squad)
        {
            Despawned.Add(squad);
            return Platoons.Remove(squad);
        }
    }

    [Fact]
    public void DustlifeSystem_implements_all_Meitou_040_observer_interfaces()
    {
        var t = typeof(DustlifeSystem);
        Assert.True(typeof(IWorldReady).IsAssignableFrom(t));
        Assert.True(typeof(ITownLifecycleObserver).IsAssignableFrom(t));
        Assert.True(typeof(ITownBuildingObserver).IsAssignableFrom(t));
        Assert.True(typeof(ITownSwitchObserver).IsAssignableFrom(t));
        Assert.True(typeof(IPlatoonObserver).IsAssignableFrom(t));
        Assert.True(typeof(IStateHashed).IsAssignableFrom(t));
    }

    [Fact]
    public void Platoon_removed_externally_kills_band_immediately_while_ByMod_does_not()
    {
        var w = new Core.World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int p0 = w.AddPlace("p0", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        int p1 = w.AddPlace("p1", "Squin", new Vector2(8000, 0), PlaceKind.Base, 3, hn);
        var b = w.FindBand(w.SpawnBand(hn, p0, BandRole.Invader, new Vector2(4000, 0), "warfare", BandTier.Advanced))!;
        w.Send(b, p1, BandRole.Invader);

        var cfg = new SquadConfig { Templates = new() { ["hn"] = ("inv", "pat") } };
        var squads = new Squads(cfg);
        var host = new FakeSquadHost();

        squads.Sync(w, host, [Vector2.Zero]);
        Assert.True(b.External);
        int platoonId = squads.SquadOf[b.Id];
        string tag = Squads.TagOf(b);

        // ByMod removal (our own despawn) must not kill the band
        squads.OnPlatoonEvent(w, platoonId, tag, PlatoonEvent.Removed, PlatoonGone.ByMod);
        Assert.True(b.Alive);

        // LostFight removal kills the band immediately
        squads.OnPlatoonEvent(w, platoonId, tag, PlatoonEvent.Removed, PlatoonGone.LostFight);
        Assert.False(b.Alive);
        Assert.Equal(1, squads.RemovedNotices);
        Assert.Empty(squads.SquadOf);
    }

    [Fact]
    public void Platoon_arrived_notice_triggers_give_back_when_unloaded()
    {
        var w = new Core.World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int p0 = w.AddPlace("p0", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        int p1 = w.AddPlace("p1", "Squin", new Vector2(8000, 0), PlaceKind.Base, 3, hn);
        var b = w.FindBand(w.SpawnBand(hn, p0, BandRole.Invader, new Vector2(4000, 0), "warfare", BandTier.Advanced))!;
        w.Send(b, p1, BandRole.Invader);

        var cfg = new SquadConfig { Templates = new() { ["hn"] = ("inv", "pat") } };
        var squads = new Squads(cfg);
        var host = new FakeSquadHost();

        squads.Sync(w, host, [Vector2.Zero]);
        int platoonId = squads.SquadOf[b.Id];

        // Stand-in arrives off screen (even if position is slightly beyond GoalRadius)
        squads.OnPlatoonEvent(w, platoonId, Squads.TagOf(b), PlatoonEvent.Arrived, PlatoonGone.None);
        Assert.Equal(1, squads.ArrivedNotices);

        squads.Sync(w, host, [Vector2.Zero]);
        Assert.False(b.External);
        Assert.Equal(1, squads.GivenBackAtGoal);
        Assert.Contains(platoonId, host.Despawned);
    }
}
