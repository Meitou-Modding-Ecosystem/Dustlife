// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>The game's side of a visible siege camp: beds, a fire and shade put up at a spot for a faction, and taken down again.</summary>
public interface ICampHost
{
    /// <summary>
    /// Puts the camp up (replacing what stood under <paramref name="key"/>). Returns the pieces standing: 0 when the ground there is not
    /// loaded yet (ask again), below 0 when this game cannot do it at all. The camp's opening looks to <paramref name="town"/>.
    /// </summary>
    int Stand(int key, Vector2 at, Vector2 town, int faction, bool large);

    void Fold(int key);
}

/// <summary>
/// The tents and fires of the siege camps (user, 2026-12-28: "we definitely need to see visible siege camps"): one camp per besieged
/// place that has a real camp squad standing outside it (<see cref="Squads.Camps"/>), at the first band's camp point, in its faction's
/// name; a bigger one from the second band on. It comes down when no camp squad is left there (the siege ended, or the player's people
/// went away). Nothing is saved: the game does not save camp furniture, so the first sync after a load puts it up again.
/// </summary>
public sealed class CampSites
{
    /// <summary>Camp keys are far below the game's own (a nest's is its site, 0 and up; a town's is -1 - site).</summary>
    public const int KeyBase = -1_000_000;

    /// <summary>A camp whose ground gave no piece is asked for again after this many syncs.</summary>
    public const int RetrySyncs = 3;

    readonly Dictionary<int, (Vector2 At, bool Large, int Faction)> _standing = [];
    readonly Dictionary<int, long> _retryAt = [];
    long _syncs;

    public long Stood, Grown, Folded, NoGround;
    public bool Unsupported { get; private set; }
    public int Count => _standing.Count;
    public IReadOnlyDictionary<int, (Vector2 At, bool Large, int Faction)> Standing => _standing;

    public static int Key(int place) => KeyBase - place;

    public void Sync(World w, Squads squads, ICampHost host)
    {
        if (Unsupported) return;
        _syncs++;
        var want = new SortedDictionary<int, (Vector2 At, int Bands, int Faction, Vector2 Town)>();
        foreach (int id in squads.Camps.Order())
        {
            if (w.FindBand(id) is not { Alive: true, State: BandState.Siege } b || w.PlaceById(b.Target) is not { } place) continue;
            if (want.TryGetValue(place.Id, out var have))
            {
                if (have.Faction == b.Faction) want[place.Id] = have with { Bands = have.Bands + 1 };
                continue;
            }

            want[place.Id] = (squads.CampAt(b.Id) ?? Squads.CampPoint(place.Pos, b.Pos, squads.Cfg.CampDistanceFor(b.Owner)), 1, b.Faction, place.Pos);
        }

        foreach (int gone in _standing.Keys.Where(k => !want.TryGetValue(k, out var x) || x.Faction != _standing[k].Faction).ToList())
        {
            host.Fold(Key(gone));
            _standing.Remove(gone);
            Folded++;
        }

        foreach (int gone in _retryAt.Keys.Where(k => !want.ContainsKey(k)).ToList()) _retryAt.Remove(gone);

        foreach (var (place, x) in want)
        {
            bool large = x.Bands >= 2;
            bool up = _standing.TryGetValue(place, out var now);
            if (up && (now.Large || !large)) continue;                       // it never shrinks while it stands
            if (!up && _retryAt.TryGetValue(place, out long at) && _syncs < at) continue;
            var centre = up ? now.At : x.At;                                 // a camp that grows stays where it is
            int pieces = host.Stand(Key(place), centre, x.Town, x.Faction, large);
            if (pieces < 0)
            {
                Unsupported = true;
                return;
            }

            if (pieces == 0)
            {
                if (up) continue;                                            // the small one stays
                NoGround++;
                _retryAt[place] = _syncs + RetrySyncs;
                continue;
            }

            _retryAt.Remove(place);
            _standing[place] = (centre, large, x.Faction);
            if (up) Grown++;
            else Stood++;
        }
    }

    /// <summary>Every camp comes down (the setting went off, or the world is left).</summary>
    public void FoldAll(ICampHost host)
    {
        foreach (int place in _standing.Keys) host.Fold(Key(place));
        Folded += _standing.Count;
        _standing.Clear();
        _retryAt.Clear();
    }

    public string Report() => Unsupported
        ? "camp furniture: this Meitou cannot put it up"
        : FormattableString.Invariant($"camp furniture: {_standing.Count} camps standing now ({Stood} put up, {Grown} grown for a second band, {Folded} taken down, {NoGround} times the ground gave no piece)");
}
