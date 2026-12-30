// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
namespace Dustlife.Game;

/// <summary>
/// Looks for another mod's API on its own clock, apart from whether there is anything to send. Until 0.7.2 the TWR and Composer links
/// looked only when a step had war news for them, so in a quiet war (no march, siege or fall for days) they never looked and the daily log
/// said "not found" while both mods were loaded (the user's 12-03 game on Meitou 0.26.2). Now each unbound link is tried on the first step
/// and then at most once per <see cref="RetryHours"/> game hours (assemblies load in any order, and a link may need its mod's world first),
/// whether or not there is news; <see cref="Step"/> is true exactly once, on the step it binds, so the system says so once.
/// </summary>
public sealed class LateBind
{
    /// <summary>Game hours between two tries while unbound (a lookup scans the loaded assemblies: cheap, but not every frame).</summary>
    public const double RetryHours = 1.0;

    double _lastTry = double.NegativeInfinity;
    bool _bound;

    /// <summary>Whether the link is bound.</summary>
    public bool Bound => _bound;

    /// <summary>How many times it looked (for the tests and the log).</summary>
    public int Tries { get; private set; }

    /// <summary>
    /// Tries to bind when unbound and the last try was <see cref="RetryHours"/> or more ago (or the clock went back: a load). True only on
    /// the step it binds.
    /// </summary>
    public bool Step(double hours, Func<bool> tryBind)
    {
        if (_bound) return false;
        if (hours - _lastTry < RetryHours && hours >= _lastTry) return false;
        _lastTry = hours;
        Tries++;
        bool ok;
        try { ok = tryBind(); }
        catch (Exception) { ok = false; }
        _bound = ok;
        return ok;
    }
}
