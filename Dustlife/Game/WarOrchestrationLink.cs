// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Globalization;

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
/// <c>IWarOrchestrationApi.ClaimRealSquad</c> / <c>ReleaseRealSquad</c>, war.orchestration 0.6.0+), with the key <c>pza.dustlife:&lt;band&gt;</c>.
/// An optional dependency read by reflection like <see cref="RivalryLink"/>, so Dustlife builds and runs without it. War Orchestration keeps the
/// claims in memory for as long as the game runs, across worlds, so Dustlife gives all of its own back when a new world starts
/// (<see cref="ReleaseAll"/>). A call that throws ends the link: Dustlife's own cap only, as without War Orchestration.
/// </summary>
public sealed class WarOrchestrationLink : ISharedSquads
{
    public const string ModId = "war.orchestration", Interface = "War.Orchestration.IWarOrchestrationApi", KeyPrefix = "pza.dustlife:";

    readonly HashSet<int> _held = [];
    readonly Action<string> _log;
    Func<string, bool>? _claim;
    Action<string>? _release;

    /// <param name="api">War Orchestration's entry, or null when it isn't loaded.</param>
    /// <param name="log">Told once when a call fails.</param>
    public WarOrchestrationLink(object? api, Action<string>? log = null)
    {
        _log = log ?? (_ => { });
        var face = api?.GetType().GetInterfaces().FirstOrDefault(i => i.FullName == Interface);
        if (face == null) return;

        try
        {
            var claim = face.GetMethod("ClaimRealSquad", [typeof(string)]);
            var release = face.GetMethod("ReleaseRealSquad", [typeof(string)]);
            if (claim?.ReturnType != typeof(bool) || release?.ReturnType != typeof(void)) return;       // older than 0.6.0, or changed

            Cap = face.GetProperty("RealSquadCap")?.GetValue(api) is int cap ? cap : -1;
            _claim = claim.CreateDelegate<Func<string, bool>>(api);
            _release = release.CreateDelegate<Action<string>>(api);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Unlink(e);
        }
    }

    /// <summary>Whether War Orchestration is loaded and shares its limit.</summary>
    public bool Linked => _claim != null && _release != null;

    public int Cap { get; } = -1;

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
