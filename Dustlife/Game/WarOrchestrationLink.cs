// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Globalization;
using System.Reflection;

namespace Dustlife.Game;

/// <summary>The real squads near the player that every mod's off-screen parties share (<see cref="Squads"/> asks it before a hand-over).</summary>
public interface ISharedSquads
{
    /// <summary>How many real squads the mods share, or -1 unknown.</summary>
    int Cap { get; }

    /// <summary>Whether <paramref name="band"/> holds one of them now.</summary>
    bool Holds(int band);

    /// <summary>Takes one for <paramref name="band"/>; false when none is free. True too for a band that holds one already.</summary>
    bool Claim(int band);

    /// <summary>Gives <paramref name="band"/>'s back; nothing when it holds none.</summary>
    void Release(int band);
}

/// <summary>
/// War Orchestration's shared limit of real squads near the player (docs/interop.md "Dustlife and War Orchestration";
/// <c>War.Orchestration.RealSquadBudget</c>, war.orchestration 0.6.0+), with the key <c>pza.dustlife:&lt;band&gt;</c>. It is found by shape on
/// the running world's systems (<see cref="Find"/>), so Dustlife builds and runs without it. It is not declared in meitou.json on purpose: the
/// game refuses a mod whose optional dependency is lower in the mod list, and a refused Dustlife is far worse than a missing limit. War
/// Orchestration keeps the claims in memory for as long as the game runs, across worlds, so Dustlife gives all of its own back when a new world
/// starts (<see cref="ReleaseAll"/>). A call that throws ends the link: Dustlife's own cap only, as without War Orchestration.
/// </summary>
public sealed class WarOrchestrationLink : ISharedSquads
{
    public const string LimitType = "War.Orchestration.RealSquadBudget", KeyPrefix = "pza.dustlife:";

    readonly HashSet<int> _held = [];
    readonly Action<string> _log;
    Func<string, bool>? _claim;
    Action<string>? _release;

    /// <param name="log">Told once when a call fails.</param>
    public WarOrchestrationLink(Action<string>? log = null) => _log = log ?? (_ => { });

    /// <summary>
    /// Links to the limit one of <paramref name="systems"/> (a world's) holds; false, and no link, when none does. What Dustlife held in the
    /// last world goes back first.
    /// </summary>
    public bool Find(IEnumerable<object> systems)
    {
        ReleaseAll();
        _claim = null;
        _release = null;
        Cap = -1;
        foreach (object system in systems)
            foreach (var field in system.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType.FullName != LimitType) continue;

                try
                {
                    if (field.GetValue(system) is { } limit && Bind(limit)) return true;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    Unlink(e);
                    return false;
                }
            }

        return false;
    }

    bool Bind(object limit)
    {
        var claim = limit.GetType().GetMethod("Claim", [typeof(string)]);
        var release = limit.GetType().GetMethod("Release", [typeof(string)]);
        if (claim?.ReturnType != typeof(bool) || release?.ReturnType != typeof(void)) return false;        // changed

        Cap = limit.GetType().GetProperty("Cap")?.GetValue(limit) is int cap ? cap : -1;
        _claim = claim.CreateDelegate<Func<string, bool>>(limit);
        _release = release.CreateDelegate<Action<string>>(limit);
        return true;
    }

    /// <summary>Whether War Orchestration is loaded and shares its limit.</summary>
    public bool Linked => _claim != null && _release != null;

    public int Cap { get; private set; } = -1;

    /// <summary>How many of the shared squads are Dustlife's now.</summary>
    public int Holding => _held.Count;

    public static string KeyOf(int band) => KeyPrefix + band.ToString(CultureInfo.InvariantCulture);

    public bool Holds(int band) => _held.Contains(band);

    public bool Claim(int band)
    {
        if (_claim is not { } claim || _held.Contains(band)) return true;

        try
        {
            if (!claim(KeyOf(band))) return false;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Unlink(e);
            return true;
        }

        _held.Add(band);
        return true;
    }

    public void Release(int band)
    {
        if (!_held.Remove(band) || _release is not { } release) return;

        try { release(KeyOf(band)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Unlink(e); }
    }

    /// <summary>Gives back everything Dustlife holds (a new world, or a war started afresh).</summary>
    public void ReleaseAll()
    {
        foreach (int band in _held.ToList()) Release(band);
    }

    void Unlink(Exception e)
    {
        _claim = null;
        _release = null;
        _held.Clear();
        _log($"War Orchestration's shared squad limit failed ({e.Message}): Dustlife's own squad cap only");
    }
}
