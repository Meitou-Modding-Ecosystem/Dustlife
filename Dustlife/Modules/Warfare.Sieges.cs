// Dustlife (A-Life for Kenshi) for Meitou: how a siege's end is told. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Modules;

public sealed partial class Warfare
{
    /// <summary>
    /// The sieges as of the last tick (besieging faction, place) and who held the place then. Made afresh from the bands in a new or loaded
    /// world, so it isn't saved.
    /// </summary>
    Dictionary<(int Faction, int Place), int>? _sieges;

    static Dictionary<(int Faction, int Place), int> SiegesNow(World w)
    {
        var now = new Dictionary<(int, int), int>();
        foreach (var b in w.Bands)
            if (b.Alive && b.State == BandState.Siege && w.PlaceById(b.Target) is { } p) now[(b.Faction, p.Id)] = p.Owner;
        return now;
    }

    /// <summary>
    /// A siege that ended this tick with the town still in its holder's hands, and not because the besiegers gave up (that is told where it
    /// happens), was broken: its last band was killed or driven off.
    /// </summary>
    Dictionary<(int Faction, int Place), int> _siegeScratch = [];

    void TellBrokenSieges(World w)
    {
        var now = _siegeScratch;
        now.Clear();
        foreach (var b in w.Bands)
            if (b.Alive && b.State == BandState.Siege && w.PlaceById(b.Target) is { } p) now[(b.Faction, p.Id)] = p.Owner;
        if (_sieges is not { } previous)
        {
            _sieges = now;
            _siegeScratch = [];
            return;
        }
        foreach (var ((faction, place), holder) in previous)
        {
            if (now.ContainsKey((faction, place)) || holder < 0 || w.PlaceById(place) is not { } p || p.Owner != holder) continue;
            w.Emit(EventType.Rout, holder, faction, place, p.Pos, 1, "siege_broken", w.Factions[faction].Name, p.Name);
        }
        _siegeScratch = previous;
        _sieges = now;
    }
}
