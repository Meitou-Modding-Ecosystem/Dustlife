// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>The game's side of a live assault: who is still on their feet in the town.</summary>
public interface ILiveSiegeHost
{
    /// <summary>People of this faction on their feet within <paramref name="radius"/> of <paramref name="at"/> (the player's are never counted).</summary>
    int Standing(int faction, Vector2 at, float radius);

    /// <summary>People of this squad on their feet within <paramref name="radius"/> of <paramref name="at"/>.</summary>
    int StandingOf(int squad, Vector2 at, float radius);
}

/// <summary>
/// The assault the player can watch and join (user, 2026-12-29: "no visible fight is truly bad. That's NOT TANGIBLE"). Until now a town
/// fell by the war's own rule whether the player's people stood in it or not, and besiegers who had become real squads took no part in
/// that rule at all. While the player's people are near a town that is ready to fall and its besiegers' real squads are there, the
/// fall waits (<see cref="Warfare.PlaceState.LiveHold"/>) and the fight in the game decides: when the attackers on their feet in the
/// town outnumber its holder's people there two to one, twice running, the holder's bands are sent away and the town falls at the next
/// step. Attackers who all die lose their bands as always, which breaks the siege. After <see cref="MaxHours"/> with no decision the
/// wait ends and the war's own rule takes over again. Main war only. Nothing is saved.
/// </summary>
public sealed class LiveSiege
{
    /// <summary>The player's people this near the town make its fall wait.</summary>
    public float NearRadius = 7000;
    /// <summary>People are counted this near the town's middle.</summary>
    public float TownRadius = 1800;
    public double MaxHours = 12;
    public int MinAttackers = 3, NeedChecks = 2;

    sealed class Watch
    {
        public double Since;
        public int Wins;
        public bool Over;
    }

    readonly Dictionary<int, Watch> _watch = [];

    public long Began, Held, Won, TimedOut;
    /// <summary>The towns whose assault began at this step, for the notice on screen.</summary>
    public List<int> JustBegan { get; } = [];
    /// <summary>The towns the besiegers took in the game at this step.</summary>
    public List<int> JustWon { get; } = [];

    public void Step(World w, Squads squads, ILiveSiegeHost host)
    {
        JustBegan.Clear();
        JustWon.Clear();
        if (w.GetModule("warfare") is not Warfare war) return;
        foreach (var ps in war.Ps) ps.LiveHold = false;

        var camps = new SortedDictionary<int, List<int>>();
        foreach (int id in squads.Camps.Order())
        {
            if (w.FindBand(id) is not { Alive: true, State: BandState.Siege, Owner: "warfare" } b || w.PlaceById(b.Target) is null) continue;
            if (!squads.SquadOf.TryGetValue(id, out int squad)) continue;
            if (!camps.TryGetValue(b.Target, out var list)) camps[b.Target] = list = [];
            list.Add(squad);
        }

        foreach (int gone in _watch.Keys.Where(k => !camps.ContainsKey(k)).ToList()) _watch.Remove(gone);

        foreach (var (placeId, squadsThere) in camps)
        {
            var place = w.PlaceById(placeId)!;
            if (placeId >= war.Ps.Count || war.Ps[placeId].Phase < 3 || w.NearestPlayerDist(place.Pos) > NearRadius)
            {
                _watch.Remove(placeId);
                continue;
            }

            if (!_watch.TryGetValue(placeId, out var watch))
            {
                _watch[placeId] = watch = new Watch { Since = w.Now };
                Began++;
                JustBegan.Add(placeId);
            }

            if (watch.Over) continue;
            if (w.Now - watch.Since > MaxHours)
            {
                watch.Over = true;                                            // no decision: the war's own rule again
                TimedOut++;
                continue;
            }

            war.Ps[placeId].LiveHold = true;
            Held++;
            int attackers = squadsThere.Sum(s => host.StandingOf(s, place.Pos, TownRadius));
            int defenders = place.Owner >= 0 ? host.Standing(place.Owner, place.Pos, TownRadius) : 0;
            watch.Wins = attackers >= MinAttackers && defenders * 2 < attackers ? watch.Wins + 1 : 0;
            if (watch.Wins < NeedChecks) continue;

            war.RouteGarrison(w, placeId);
            war.Ps[placeId].LiveHold = false;
            watch.Over = true;
            Won++;
            JustWon.Add(placeId);
        }
    }

    public void Clear() => _watch.Clear();

    public string Report() => FormattableString.Invariant(
        $"live assaults: {Began} begun near your people ({Won} won by the besiegers in the game, {TimedOut} left to the war's own rule after {MaxHours:0.#} h), {_watch.Count(x => !x.Value.Over)} going on now, {Held} checks while a fall waited");
}
