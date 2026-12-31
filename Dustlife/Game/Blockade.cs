// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Collections.Concurrent;
using System.Numerics;
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>One of the player's people near a camp, with the food it carries (bags included).</summary>
public readonly record struct Carrier(long Id, Vector2 Pos, int Food);

/// <summary>The game's side of a blockade: who carries food near a camp, and what the camp's squad does about it.</summary>
public interface IBlockadeHost
{
    /// <summary>The player's people within <paramref name="radius"/> of <paramref name="at"/> who carry food, the nearest first.</summary>
    IReadOnlyList<Carrier> Carriers(Vector2 at, float radius);

    /// <summary>The squad's leader walks up to the carrier and says the line; the leader's id, or -1 when nobody of the squad can.</summary>
    long Challenge(int squad, long carrier, string line);

    /// <summary>All food of the player's people there goes to the squad; the units taken.</summary>
    int TakeFood(int squad, Vector2 at, float radius);

    /// <summary>The squad turns on the player's people there (that squad only, for a few hours: the faction's standing is left alone).</summary>
    void Attack(int squad, Vector2 at, float radius, string line);

    void Say(int squad, string line);
}

/// <summary>
/// The answers given in the conversation window, and what the window may offer: written by the world's step, read and answered on the
/// interface's thread (<c>AddDialogueReplies</c>).
/// </summary>
public static class BlockadeTalk
{
    /// <summary>The challenges open now, by the challenging leader's id: the place and its name.</summary>
    static volatile IReadOnlyDictionary<long, (int Place, string Town)> s_open = new Dictionary<long, (int, string)>();
    static readonly ConcurrentQueue<(int Place, bool HandOver)> Answers = new();

    public static IReadOnlyDictionary<long, (int Place, string Town)> Open => s_open;

    public static void Publish(IReadOnlyDictionary<long, (int Place, string Town)> open) => s_open = open;

    public static void Answer(int place, bool handOver) => Answers.Enqueue((place, handOver));

    public static bool TryTake(out (int Place, bool HandOver) answer) => Answers.TryDequeue(out answer);

    public static void Clear()
    {
        s_open = new Dictionary<long, (int, string)>();
        while (Answers.TryDequeue(out _)) { }
    }
}

/// <summary>
/// Besiegers stop and search (user, 2026-12-28: "besiegers will try to intercept people, check their bags for contraband and food in this
/// context would be like, nope, hand it over or fight"). At a siege camp whose faction is not the player's enemy already, one of the
/// player's people who comes near carrying food is challenged: the camp's leader walks up and demands it. Handing it over costs the food;
/// refusing, or still standing there with it when the patience runs out, turns that camp on the player's people; walking away with it, or
/// no longer carrying any, ends it. Nothing is saved: a challenge lasts minutes.
/// </summary>
public sealed class Blockade
{
    public float StopRadius = 700, LeaveRadius = 1100;
    /// <summary>How long the camp waits for an answer (game hours).</summary>
    public double GraceHours = 0.5;
    /// <summary>After a search is over the camp leaves the player's people alone this long (they paid, or they fought).</summary>
    public double CooldownHours = 6;
    /// <summary>After someone walked off: they are stopped again this soon.</summary>
    public double WalkedOffHours = 0.5;

    sealed class Stop
    {
        public int Squad;
        public long Leader;
        public double Deadline;
        public Vector2 At;
        public string Town = "";
    }

    readonly Dictionary<int, Stop> _stops = [];
    readonly Dictionary<int, double> _quietUntil = [];

    public long Stopped, HandedOver, UnitsTaken, Refused, Ignored, WalkedOff, NoLeader;
    public int Open => _stops.Count;

    public void Step(World w, Squads squads, IBlockadeHost host, Func<int, bool> hostileToPlayer, Func<string, string> text, Func<string, string, string> format)
    {
        var camps = new SortedDictionary<int, (int Squad, Vector2 At, int Faction, string Town)>();
        foreach (int id in squads.Camps.Order())
        {
            if (w.FindBand(id) is not { Alive: true, State: BandState.Siege } b || w.PlaceById(b.Target) is not { } place) continue;
            if (camps.ContainsKey(place.Id) || !squads.SquadOf.TryGetValue(id, out int squad)) continue;
            camps[place.Id] = (squad, squads.CampAt(id) ?? Squads.CampPoint(place.Pos, b.Pos, squads.Cfg.CampDistanceFor(b.Owner)), b.Faction, place.Name);
        }

        while (BlockadeTalk.TryTake(out var answer))
        {
            if (!_stops.Remove(answer.Place, out var stop)) continue;
            if (answer.HandOver) Pay(w, host, answer.Place, stop, text);
            else Fight(w, host, answer.Place, stop, text, ref Refused);
        }

        foreach (int gone in _stops.Keys.Where(k => !camps.ContainsKey(k)).ToList()) _stops.Remove(gone);
        foreach (int gone in _quietUntil.Keys.Where(k => _quietUntil[k] <= w.Now).ToList()) _quietUntil.Remove(gone);

        foreach (var (place, camp) in camps)
        {
            if (_stops.TryGetValue(place, out var stop))
            {
                if (host.Carriers(stop.At, LeaveRadius).Count == 0)
                {
                    _stops.Remove(place);
                    _quietUntil[place] = w.Now + WalkedOffHours;
                    WalkedOff++;
                    host.Say(stop.Squad, text("Keep walking."));
                }
                else if (w.Now >= stop.Deadline)
                {
                    _stops.Remove(place);
                    Fight(w, host, place, stop, text, ref Ignored);
                }

                continue;
            }

            if (_quietUntil.ContainsKey(place) || hostileToPlayer(camp.Faction)) continue;
            var carriers = host.Carriers(camp.At, StopRadius);
            if (carriers.Count == 0) continue;
            long leader = host.Challenge(camp.Squad, carriers[0].Id, format("Halt! Nothing goes into {1}. Hand over the food, or we take it.", camp.Town));
            if (leader < 0)
            {
                NoLeader++;
                continue;
            }

            _stops[place] = new Stop { Squad = camp.Squad, Leader = leader, Deadline = w.Now + GraceHours, At = camp.At, Town = camp.Town };
            Stopped++;
        }

        BlockadeTalk.Publish(_stops.ToDictionary(kv => kv.Value.Leader, kv => (kv.Key, kv.Value.Town)));
    }

    void Pay(World w, IBlockadeHost host, int place, Stop stop, Func<string, string> text)
    {
        UnitsTaken += host.TakeFood(stop.Squad, stop.At, LeaveRadius);
        HandedOver++;
        _quietUntil[place] = w.Now + CooldownHours;
        host.Say(stop.Squad, text("Good. Now move along."));
    }

    void Fight(World w, IBlockadeHost host, int place, Stop stop, Func<string, string> text, ref long counter)
    {
        counter++;
        _quietUntil[place] = w.Now + CooldownHours;
        host.Attack(stop.Squad, stop.At, LeaveRadius, text("Then we take it. Get them!"));
    }

    public void Clear()
    {
        _stops.Clear();
        _quietUntil.Clear();
        BlockadeTalk.Clear();
    }

    public string Report() => FormattableString.Invariant(
        $"blockade: {Stopped} of your people stopped with food at a siege camp ({HandedOver} handed it over, {UnitsTaken} units taken; {Refused} refused and {Ignored} gave no answer in time, and were attacked; {WalkedOff} walked away), {_stops.Count} open now, {NoLeader} times no one of the camp could walk up");
}
