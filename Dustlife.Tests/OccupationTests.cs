// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Xunit;

namespace Dustlife.Tests;

public sealed class OccupationTests
{
    sealed class FakeOccupationHost : IOccupationHost
    {
        public readonly Dictionary<int, int> SiteOwners = [];
        public readonly HashSet<int> LoadedSites = [];
        public readonly Dictionary<int, int> WithheldBySite = [];
        public readonly Dictionary<int, (int Faction, string Template, Vector2 Pos, string Tag, bool Loaded)> Squads = [];
        public readonly List<int> ReleasedSites = [];
        public readonly List<int> ReleasedSquads = [];
        public int GatherCalls;
        int _next = 500;

        public bool CanWithhold { get; set; } = true;
        public int GameOwner(int site) => SiteOwners.GetValueOrDefault(site, -1);
        public bool SiteLoaded(int site) => LoadedSites.Contains(site);

        public int WithholdDefeated(int site, int defeatedGameFaction)
        {
            if (WithheldBySite.ContainsKey(site)) return 0;
            WithheldBySite[site] = 6;
            return 6;
        }

        public int ReleaseWithheld(int site)
        {
            ReleasedSites.Add(site);
            return WithheldBySite.Remove(site, out int n) ? n : 0;
        }

        public int Spawn(int faction, string template, int site, Vector2 at, string tag)
        {
            int id = _next++;
            Squads[id] = (faction, template, at, tag, true);
            return id;
        }

        public (bool Dead, bool Loaded, Vector2 Pos)? Look(int squad) =>
            Squads.TryGetValue(squad, out var s) ? (false, s.Loaded, s.Pos) : null;

        public bool Despawn(int squad) => Squads.Remove(squad);
        public void ReleaseSquad(int squad) => ReleasedSquads.Add(squad);
        public IEnumerable<(int Squad, string Tag)> Tagged() => Squads.Select(kv => (kv.Key, kv.Value.Tag));
        public bool Gather(int squad, Vector2 at, float loose) { GatherCalls++; return true; }
        public bool Fighting(int squad) => false;
        public void Defend(int squad) { }
        public void StandDown(int squad) { }
    }

    static (World W, int StackId, int Hn, int Shek) MakeWorld()
    {
        var w = new World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int shek = w.AddFaction("shek", "Shek Kingdom", false, false);
        int stack = w.AddPlace("town_stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, shek);
        return (w, stack, hn, shek);
    }

    [Fact]
    public void OccupyingGuards_is_on_by_default() => Assert.True(new DustlifeSettings().OccupyingGuards);

    [Fact]
    public void Conquered_town_without_override_withholds_old_guards_and_posts_winners_near_player()
    {
        var (w, stack, hn, shek) = MakeWorld();
        var host = new FakeOccupationHost();
        host.SiteOwners[10] = 100; // game still has HN (100), war has Shek (200)
        host.LoadedSites.Add(10);

        var occ = new Occupation();
        var siteOf = new Dictionary<int, int> { [stack] = 10 };
        int[] gameFac = [100, 200];

        occ.Sync(w, host, siteOf, gameFac, k => k == "shek" ? "shek_patrol" : null, [new Vector2(3500, 0)]);

        Assert.Equal(6, occ.Withheld);
        Assert.Contains(10, occ.WithheldSites);
        Assert.Single(occ.Garrisons);
        Assert.Equal(shek, occ.Garrisons[stack].Faction);
        Assert.Single(host.Squads);
        Assert.Equal("shek_patrol", host.Squads.Values.Single().Template);

        // Steer gathers loaded occupying squad inside town
        occ.Steer(w, host);
        Assert.Equal(1, host.GatherCalls);

        // Original owner (HN) retakes the town -> withheld guards return and occupying squad is released
        w.Places[stack].Owner = hn;
        occ.Sync(w, host, siteOf, gameFac, _ => "hn_patrol", [new Vector2(3500, 0)]);

        Assert.Empty(occ.Garrisons);
        Assert.Empty(occ.WithheldSites);
        Assert.Contains(10, host.ReleasedSites);
        Assert.Equal(6, occ.Released);
        Assert.Single(host.ReleasedSquads);
    }

    [Fact]
    public void Town_whose_game_override_already_matches_winner_needs_no_occupation()
    {
        var (w, stack, _, _) = MakeWorld();
        var host = new FakeOccupationHost();
        host.SiteOwners[10] = 200; // game already switched to Shek (200)
        host.LoadedSites.Add(10);

        var occ = new Occupation();
        occ.Sync(w, host, new Dictionary<int, int> { [stack] = 10 }, [100, 200], _ => "shek_patrol", [new Vector2(3500, 0)]);

        Assert.Equal(0, occ.Withheld);
        Assert.Empty(occ.Garrisons);
        Assert.Empty(host.Squads);
    }

    [Fact]
    public void Unloaded_occupying_squad_despawns_when_player_leaves_range()
    {
        var (w, stack, _, _) = MakeWorld();
        var host = new FakeOccupationHost();
        host.SiteOwners[10] = 100;

        var occ = new Occupation();
        var siteOf = new Dictionary<int, int> { [stack] = 10 };
        int[] gameFac = [100, 200];

        occ.Sync(w, host, siteOf, gameFac, _ => "shek_patrol", [new Vector2(3500, 0)]);
        int sqId = Assert.Single(occ.Garrisons).Value.Squad;
        host.Squads[sqId] = host.Squads[sqId] with { Loaded = false };

        occ.Sync(w, host, siteOf, gameFac, _ => "shek_patrol", [new Vector2(20000, 0)]);

        Assert.Empty(occ.Garrisons);
        Assert.Empty(host.Squads);
        Assert.Equal(1, occ.Despawned);
    }

    [Fact]
    public void MidGame_TownWatch_callback_registers_new_faction_and_updates_GameRelations()
    {
        var w = new World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int blister = w.AddPlace("blister", "Blister Hill", Vector2.Zero, PlaceKind.Base, 3, hn);
        var rel = new GameRelations([10], (a, b) => a != b, _ => false);

        var watch = new TownWatch();
        watch.Prime([("blister", new TownVersion("", "hn"))]);

        var changed = watch.Poll(w, [("blister", new TownVersion("blister_flotsam", "flotsam"))], rel, (key, _) =>
        {
            int idx = w.AddFaction(key, "Flotsam Ninjas", false, false);
            rel.Add(42);
            return idx;
        });

        Assert.Equal([blister], changed);
        int flotsam = w.FindFaction("flotsam");
        Assert.True(flotsam >= 0);
        Assert.Equal(flotsam, w.Places[blister].Owner);
        Assert.True(rel.Hostile(hn, flotsam));
    }
}
