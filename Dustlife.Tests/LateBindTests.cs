// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Game;
using Xunit;

namespace Dustlife.Tests;

/// <summary>
/// The links bind on their own clock, news or not: the user's 12-03 game (Meitou 0.26.2) logged "not found" for TWR and the Composer every
/// day of a quiet war while both were loaded, because the links only looked when they had news to send.
/// </summary>
public sealed class LateBindTests
{
    public static class QuietComposer
    {
        public const int Version = 2;
        public static bool Active => true;

        public static IReadOnlyDictionary<string, object> Propose(string source, string id, string kind, string arc, double intensity, bool hostile,
            double earliest, double latest, double durationHours, double closeness, int ties, string reason, double now) =>
            new Dictionary<string, object> { ["Answer"] = "go" };

        public static bool Ended(string source, string id, double now) => true;
    }

    public static class QuietTwr
    {
        public const int Version = 6;
        public static bool ReportAtNode(string node, string kind, string faction, string text, int weight, string source) => true;
        public static bool Report(string kind, string place, string faction, string text, int weight, string source) => true;
    }

    [Fact]
    public void QuietWarStillBindsBothLinksOnTheFirstStep()
    {
        var composer = new ComposerLink(() => typeof(QuietComposer));
        var twr = new WastelandLink(() => typeof(QuietTwr));
        var (cb, tb) = (new LateBind(), new LateBind());
        // no news at all: the old path (Forward with no events) never looked
        composer.Forward(new Core.World(), []);
        Assert.False(composer.Bound);
        Assert.True(cb.Step(479 * 24.0, composer.Bind));
        Assert.True(tb.Step(479 * 24.0, twr.Bind));
        Assert.True(composer.Bound);
        Assert.True(twr.Bound);
        Assert.Contains("linked", composer.Summary());
        // said once: later steps return false and look no more
        Assert.False(cb.Step(479 * 24.0 + 5, composer.Bind));
        Assert.Equal(1, cb.Tries);
    }

    [Fact]
    public void AModThatTurnsUpLaterIsBoundWithinTheRetryHour()
    {
        Type? there = null;
        var link = new ComposerLink(() => there);
        var b = new LateBind();
        int said = 0;
        double boundAt = double.NaN;
        for (double h = 100; h < 130; h += 0.1)
        {
            if (h >= 110.05) there = typeof(QuietComposer);
            if (b.Step(h, link.Bind)) { said++; boundAt = h; }
        }

        Assert.Equal(1, said);
        Assert.InRange(boundAt, 110.05, 110.05 + LateBind.RetryHours + 1e-9);
        Assert.True(b.Tries <= (int)Math.Ceiling((boundAt - 100) / LateBind.RetryHours) + 1, $"{b.Tries} tries: it must not look every step");
    }

    [Fact]
    public void ALoadThatTurnsTheClockBackTriesAgainAtOnce()
    {
        var b = new LateBind();
        bool ok = false;
        Assert.False(b.Step(500, () => ok));
        ok = true;
        Assert.True(b.Step(400, () => ok));                 // an earlier save loaded: the clock went back
    }

    [Fact]
    public void AThrowingLookupIsNotBoundAndIsTriedAgain()
    {
        var b = new LateBind();
        Assert.False(b.Step(0, () => throw new InvalidOperationException("broken")));
        Assert.False(b.Bound);
        Assert.True(b.Step(LateBind.RetryHours, () => true));
    }

    [Fact]
    public void ATooOldComposerStaysUnbound()
    {
        var link = new ComposerLink(() => typeof(string));    // no Version field
        var b = new LateBind();
        Assert.False(b.Step(0, link.Bind));
        Assert.Contains("not found", link.Summary());
    }
}
