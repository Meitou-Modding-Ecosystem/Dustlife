// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Meitou.Simulation;

namespace Dustlife.Tests;

public sealed class TownOverridesTests
{
    sealed class FakeOverrideHost : ITownOverrideHost
    {
        public readonly Dictionary<int, string> Versions = [];
        public readonly Dictionary<(int Site, string Faction), string?> Lookup = [];
        public readonly HashSet<int> LoadedSites = [];
        public readonly Dictionary<int, bool> Holds = [];
        public readonly Dictionary<int, int> PlatoonFactions = [];
        public readonly List<(int Platoon, int TargetSite)> Rehomed = [];
        public Action<int, string?>? OnApply;

        public string CurrentVersion(int site) => Versions.GetValueOrDefault(site, "");

        public string? FindOverrideForFaction(int site, string factionKey) =>
            Lookup.TryGetValue((site, factionKey), out var id) ? id : null;

        public bool ApplyTownVersion(int site, string? townId)
        {
            if (LoadedSites.Contains(site)) return false;
            Versions[site] = townId ?? "";
            OnApply?.Invoke(site, townId);
            return true;
        }

        public bool HoldTown(int site, bool held)
        {
            Holds[site] = held;
            return true;
        }

        public int PlatoonFaction(int platoonId) => PlatoonFactions.GetValueOrDefault(platoonId, -1);

        public bool RehomePlatoon(int platoonId, int targetSite)
        {
            Rehomed.Add((platoonId, targetSite));
            return true;
        }
    }

    [Fact]
    public void Capture_defers_while_loaded_then_switches_holds_and_rehomes_garrison()
    {
        var w = new Core.World();
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int shek = w.AddFaction("shek", "Shek Kingdom", false, false);
        int stack = w.AddPlace("town_stack", "Stack", new Vector2(0, 0), PlaceKind.Base, 3, shek);
        int blister = w.AddPlace("town_blister", "Blister Hill", new Vector2(5000, 0), PlaceKind.Base, 3, hn);

        var siteOf = new Dictionary<int, int> { [stack] = 10, [blister] = 20 };
        var placeOf = new Dictionary<int, int> { [10] = stack, [20] = blister };
        int[] gameFac = [100, 200];

        var host = new FakeOverrideHost();
        host.Lookup[(10, "shek")] = "town_stack_shek";
        host.LoadedSites.Add(10); // player is currently in Stack
        host.PlatoonFactions[77] = 100; // HN garrison platoon

        var overrides = new TownOverrides();
        bool sawOurs = false;
        host.OnApply = (site, _) =>
        {
            sawOurs = overrides.OnTownSwitched(w, site, [77], host, siteOf, placeOf, gameFac);
        };

        var cap = new WorldEvent(1, 20, EventType.Capture, shek, hn, stack, Vector2.Zero, 3, "captured", ["Stack", "Shek"]);
        overrides.Step(w, [cap], host, siteOf);

        // Still loaded -> deferred
        Assert.Equal(1, overrides.DeferredLoaded);
        Assert.Equal(0, overrides.Applied);
        Assert.True(overrides.Pending.ContainsKey("town_stack"));

        // Player leaves Stack -> applies override, sets hold, and rehomes HN platoon 77 to Blister Hill (site 20)
        host.LoadedSites.Remove(10);
        overrides.Step(w, [], host, siteOf);

        Assert.Equal(1, overrides.Applied);
        Assert.Empty(overrides.Pending);
        Assert.Contains("town_stack", overrides.Held);
        Assert.True(host.Holds[10]);
        Assert.Equal("town_stack_shek", host.Versions[10]);
        Assert.True(sawOurs);
        Assert.Single(host.Rehomed);
        Assert.Equal((77, 20), host.Rehomed[0]);
    }

    [Fact]
    public void Save_load_and_reapply_holds_restores_town_holds()
    {
        var w = new Core.World();
        int shek = w.AddFaction("shek", "Shek Kingdom", false, false);
        int stack = w.AddPlace("town_stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, shek);
        var siteOf = new Dictionary<int, int> { [stack] = 10 };

        var host = new FakeOverrideHost();
        host.Lookup[(10, "shek")] = "town_stack_shek";
        var overrides = new TownOverrides();
        var cap = new WorldEvent(1, 20, EventType.Capture, shek, -1, stack, Vector2.Zero, 3, "captured", ["Stack", "Shek"]);
        overrides.Step(w, [cap], host, siteOf);

        var h1 = new StateHasher();
        overrides.Hash(ref h1);

        using var ms = new MemoryStream();
        overrides.Write(ms);
        ms.Position = 0;

        var loaded = new TownOverrides();
        Assert.Equal(1, loaded.Read(ms));

        var h2 = new StateHasher();
        loaded.Hash(ref h2);
        Assert.Equal(h1.Value, h2.Value);

        var freshHost = new FakeOverrideHost();
        loaded.ReapplyHolds(w, freshHost, siteOf);
        Assert.True(freshHost.Holds[10]);
    }

    [Fact]
    public void Old_saves_without_town_sections_load_cleanly_in_LinkSave()
    {
        var w = new Core.World();
        var twr = new WastelandLink();
        var outlaws = new OutlawLink();
        var impact = new TownImpact();
        var overrides = new TownOverrides();

        using var ms = new MemoryStream();
        twr.Write(ms, w);
        outlaws.Write(ms);
        ms.Position = 0;

        var res = LinkSave.Read(ms, w, twr, outlaws, impact, overrides);
        Assert.Null(res.Damage);
        Assert.Equal(0, res.TownImpactCount);
        Assert.Equal(0, res.TownOverrideCount);
    }
}

public class VersionPickTests
{
    static VersionCandidate C(string id, int depth, int order, int conditions, int unmet) => new(id, depth, order, conditions, unmet);

    [Fact]
    public void No_version_gives_none() => Assert.Null(TownOverrides.PickVersion([]));

    [Fact]
    public void The_first_stage_wins_over_a_later_one_listed_first()
    {
        // the Hub with Reactive World: stage 3 hangs under stage 2, and no stage's story conditions hold after a plain conquest
        var pick = TownOverrides.PickVersion([C("stage 3", 3, 0, 3, 3), C("stage 2", 2, 1, 2, 2), C("stage 1", 1, 2, 1, 1)]);
        Assert.Equal("stage 1", pick);
    }

    [Fact]
    public void Of_two_first_stages_the_one_nearest_the_world_as_it_is_wins()
    {
        // Stack: "Prosperous" asks for more that is not so than "takeover"
        var pick = TownOverrides.PickVersion([C("prosperous", 1, 0, 3, 3), C("takeover", 1, 1, 1, 1)]);
        Assert.Equal("takeover", pick);
    }

    [Fact]
    public void A_version_the_game_would_accept_now_wins_and_the_heaviest_of_those()
    {
        var pick = TownOverrides.PickVersion([C("plain", 1, 0, 0, 0), C("one holds", 2, 1, 1, 0), C("two hold", 2, 2, 2, 0), C("unmet", 1, 3, 4, 1)]);
        Assert.Equal("two hold", pick);
    }

    [Fact]
    public void With_one_version_nothing_changes() => Assert.Equal("only", TownOverrides.PickVersion([C("only", 2, 0, 2, 2)]));

    [Fact]
    public void Equal_versions_keep_the_data_order() =>
        Assert.Equal("a", TownOverrides.PickVersion([C("a", 1, 0, 1, 1), C("b", 1, 1, 1, 1)]));
}
