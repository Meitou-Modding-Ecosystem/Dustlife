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
        public static double RetryAt { get; set; } = double.NaN;
        public static double Cap { get; set; } = 85;
        public static readonly List<(string Source, string Id, string Kind, string Arc, double Intensity, double Closeness, int Ties)> Calls = [];
        public static readonly List<(string Source, string Id, double Now)> EndedCalls = [];

        public static void Reset()
        {
            Active = true;
            NextAnswer = "go";
            RetryAt = double.NaN;
            Cap = 85;
            Calls.Clear();
            EndedCalls.Clear();
        }

        public static IReadOnlyDictionary<string, object> Propose(string source, string id, string kind, string arc, double intensity, bool hostile,
            double earliest, double latest, double durationHours, double closeness, int ties, string reason, double now)
        {
            Calls.Add((source, id, kind, arc, intensity, closeness, ties));
            return new Dictionary<string, object> { ["Answer"] = NextAnswer, ["Why"] = "ok", ["RetryAt"] = RetryAt };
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

    static WorldEvent Siege(long seq, float at) => new(seq, at, EventType.SiegeBegan, 1, 0, 0, new Vector2(1000, 0), 2, "siege_begin", []);

    static WorldEvent Broken(long seq, float at) => new(seq, at, EventType.Rout, 0, 1, 0, new Vector2(1000, 0), 1, "siege_broken", []);

    static void To(World w, double hour)
    {
        while (w.Now < hour) w.Tick((float)Math.Min(1, hour - w.Now), new NoRelations());
    }

    sealed class NoRelations : IRelations
    {
        public bool Hostile(int a, int b) => false;

        public bool HostileToPlayer(int faction) => false;
    }

    [Fact]
    public void ABeatToldToWaitIsAskedForAgainUntilItGoes()
    {
        FakeComposerApi.Reset();
        var w = MakeWorld();
        var link = new ComposerLink(() => typeof(FakeComposerApi));
        (FakeComposerApi.NextAnswer, FakeComposerApi.RetryAt) = ("wait", 5);
        link.Forward(w, [Siege(1, 0)]);
        Assert.Equal(1, link.Waiting);
        To(w, 4);
        link.AskAgain(w);
        Assert.Single(FakeComposerApi.Calls);                      // not before RetryAt
        To(w, 5);
        FakeComposerApi.NextAnswer = "go";
        link.AskAgain(w);
        Assert.Equal(["dustlife:1", "dustlife:1"], FakeComposerApi.Calls.Select(c => c.Id));
        Assert.Equal((0, 1, 1, 1), (link.Waiting, link.Go, link.Again, link.Proposed));
        link.AskAgain(w);
        Assert.Equal(2, FakeComposerApi.Calls.Count);              // a go is asked once
    }

    [Fact]
    public void ASiegeOverBeforeItsMomentIsNotAskedForAgain()
    {
        FakeComposerApi.Reset();
        var w = MakeWorld();
        var link = new ComposerLink(() => typeof(FakeComposerApi));
        (FakeComposerApi.NextAnswer, FakeComposerApi.RetryAt) = ("wait", 5);
        link.Forward(w, [Siege(1, 0)]);
        FakeComposerApi.NextAnswer = "no";
        link.Forward(w, [Broken(2, 1)]);
        Assert.Equal(0, link.Waiting);
        Assert.Contains(FakeComposerApi.EndedCalls, e => e.Id == "dustlife:1");
        To(w, 6);
        link.AskAgain(w);
        Assert.Equal(1, FakeComposerApi.Calls.Count(c => c.Kind == "war.siege"));
    }

    [Fact]
    public void ASiegeShownBeforeALoadEndsAfterIt()
    {
        FakeComposerApi.Reset();
        var w = MakeWorld();
        w.Events.Add(Siege(1, 0));                                 // kept in the save; the link is new
        new ComposerLink(() => typeof(FakeComposerApi)).Forward(w, [Broken(2, 1)]);
        Assert.Equal("dustlife:1", Assert.Single(FakeComposerApi.EndedCalls).Id);
    }

    [Fact]
    public void ABeatIsNeverBiggerThanTheDramaSettingTakes()
    {
        FakeComposerApi.Reset();
        FakeComposerApi.Cap = 60;                                  // calm
        new ComposerLink(() => typeof(FakeComposerApi)).Forward(MakeWorld(), [Siege(1, 0)]);
        Assert.Equal(60, Assert.Single(FakeComposerApi.Calls).Intensity);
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
