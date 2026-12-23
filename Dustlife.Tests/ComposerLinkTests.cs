// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Xunit;

namespace Dustlife.Tests;

public sealed class ComposerLinkTests
{
    static class FakeComposerApi
    {
        public const int Version = 1;
        public static bool Active { get; set; } = true;
        public static string NextAnswer { get; set; } = "go";
        public static readonly List<(string Source, string Id, string Kind, string Arc, double Intensity, double Closeness, int Ties)> Calls = [];
        public static readonly List<(string Source, string Id, double Now)> EndedCalls = [];

        public static void Reset()
        {
            Active = true;
            NextAnswer = "go";
            Calls.Clear();
            EndedCalls.Clear();
        }

        public static IReadOnlyDictionary<string, object> Propose(string source, string id, string kind, string arc, double intensity, bool hostile,
            double earliest, double latest, double durationHours, double closeness, int ties, string reason, double now)
        {
            Calls.Add((source, id, kind, arc, intensity, closeness, ties));
            return new Dictionary<string, object> { ["Answer"] = NextAnswer, ["Why"] = "ok", ["RetryAt"] = double.NaN };
        }

        public static bool Ended(string source, string id, double now)
        {
            EndedCalls.Add((source, id, now));
            return true;
        }
    }

    static World MakeWorld()
    {
        var w = new World();
        w.Factions.Add(new Faction { Id = 0, Key = "hn", Name = "Holy Nation" });
        w.Factions.Add(new Faction { Id = 1, Key = "shek", Name = "Shek Kingdom" });
        w.Places.Add(new Place { Id = 0, Key = "stack", Name = "Stack", Pos = new Vector2(1000, 0), Owner = 0 });
        w.PlayerPos.Add(new Vector2(1000, 0)); // right at Stack -> closeness 1, ties 1
        return w;
    }

    [Fact]
    public void ProposesSiegeAndEndsItOnFall()
    {
        FakeComposerApi.Reset();
        var w = MakeWorld();
        var link = new ComposerLink(() => typeof(FakeComposerApi));

        var ev1 = new WorldEvent(1, 10, EventType.SiegeBegan, 1, 0, 0, new Vector2(1000, 0), 2, "siege", []);
        var ev2 = new WorldEvent(2, 20, EventType.Capture, 1, 0, 0, new Vector2(1000, 0), 3, "took_siege", []);
        link.Forward(w, [ev1, ev2]);

        Assert.True(link.Bound);
        Assert.Equal(2, link.Proposed);
        Assert.Equal(2, link.Go);
        Assert.Equal(1, link.EndedCount);
        Assert.Equal("war.siege", FakeComposerApi.Calls[0].Kind);
        Assert.Equal("war.fall", FakeComposerApi.Calls[1].Kind);
        Assert.Equal("war:stack", FakeComposerApi.Calls[0].Arc);
        Assert.Equal(1.0, FakeComposerApi.Calls[0].Closeness, 3);
        Assert.Equal(1, FakeComposerApi.Calls[0].Ties);
        Assert.Single(FakeComposerApi.EndedCalls);
        Assert.Equal("dustlife:1", FakeComposerApi.EndedCalls[0].Id);
    }

    [Fact]
    public void SkipsGracefullyWhenComposerMissingOrInactive()
    {
        var w = MakeWorld();
        var ev = new WorldEvent(1, 10, EventType.SiegeBegan, 1, 0, 0, new Vector2(1000, 0), 2, "siege", []);

        var missing = new ComposerLink(() => null);
        missing.Forward(w, [ev]);
        Assert.False(missing.Bound);
        Assert.Equal(0, missing.Proposed);

        FakeComposerApi.Reset();
        FakeComposerApi.Active = false;
        var inactive = new ComposerLink(() => typeof(FakeComposerApi));
        inactive.Forward(w, [ev]);
        Assert.True(inactive.Bound);
        Assert.Equal(0, inactive.Proposed);
        Assert.Empty(FakeComposerApi.Calls);
    }

    [Fact]
    public void CapsProposalsPerStep()
    {
        FakeComposerApi.Reset();
        var w = MakeWorld();
        var link = new ComposerLink(() => typeof(FakeComposerApi));
        var events = Enumerable.Range(1, ComposerLink.MaxPerStep + 3)
            .Select(i => new WorldEvent(i, i, EventType.Invasion, 1, 0, 0, new Vector2(1000, 0), 2, "march", []))
            .ToList();

        link.Forward(w, events);
        Assert.Equal(ComposerLink.MaxPerStep, link.Proposed);
        Assert.Equal(3, link.Capped);
    }
}
