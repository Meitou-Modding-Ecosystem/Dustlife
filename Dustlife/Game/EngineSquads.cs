// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// <see cref="ISquadHost"/> on Meitou 0.40.0's typed world hooks: <c>SpawnPlatoon</c>, <c>Platoon.ModTag</c>, named
/// <c>HoldPlatoon</c> / <c>SendPlatoon</c> (saved with the platoon and its goal), and <c>DespawnPlatoon</c>. Serial phases only
/// (Dustlife's system runs in <c>SlowWorld</c>).
/// </summary>
public sealed class EngineSquads(Meitou.Simulation.World world, PopulationSystem population, IReadOnlyList<int> gameFaction, IReadOnlyDictionary<int, int> siteOfPlace)
    : ISquadHost
{
    /// <summary>A squad is placed this far at most from the band (a ring round it, never outside).</summary>
    public const float SpawnRing = 600;

    /// <summary>Why the last spawn was refused, for the log ("" when it wasn't).</summary>
    public string LastRefusal { get; private set; } = "";

    public bool CanGiveBack => true;

    public bool GiveBack(int squad) => population.DespawnPlatoon(world, squad);

    public bool Loaded(int squad) => world.Platoons.Find(squad) is not { State: PlatoonState.Unloaded };

    /// <summary>On Meitou 0.40.0 (API 3+) a hold is off screen only: loaded members run their package on their own.</summary>
    public bool HoldStopsLoaded => false;

    /// <summary>One leg of a march in view (world units): a little more than a squad walks between two syncs, so its own mind gets the gaps.</summary>
    public const float Leg = 1200;

    /// <summary>Re-issue a leg only when a walking character has at most this distance left to its current move point (world units).</summary>
    public const float RenewWithin = 350;

    public bool March(int squad, Vector2 goal) => Walk(squad, goal, 50);

    public bool Gather(int squad, Vector2 at, float loose) => Walk(squad, at, loose);

    /// <summary>
    /// Whether a character already walking toward <paramref name="currentPoint"/> can keep its active path instead of replacing it with a
    /// fresh <see cref="Leg"/>: true when its current point still moves closer to <paramref name="goal"/> and is either the final leg or still
    /// farther than <paramref name="renewWithin"/> ahead.
    /// </summary>
    public static bool KeepWalking(Vector2 here, Vector2 currentPoint, Vector2 goal, float within, float renewWithin = RenewWithin)
    {
        float d = Vector2.Distance(here, goal);
        float curToGoal = Vector2.Distance(currentPoint, goal);
        if (curToGoal >= d) return false;
        return curToGoal <= within || Vector2.Distance(here, currentPoint) > renewWithin;
    }

    bool Walk(int squad, Vector2 goal, float within)
    {
        if (world.Platoons.Find(squad) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } sq) return false;
        var table = world.Characters;
        var walkers = new List<(Meitou.Simulation.CharacterId Id, int Slot, Vector3 At, Meitou.Simulation.CharacterCold Cold)>();
        foreach (var id in sq.Members)
        {
            if (!table.TryResolveNext(id, out int slot) || !table.Next[slot].Alive || table.Cold(slot) is not { } c) continue;
            if (c is { InCombat: true, Medical: not { Incapacitated: true } }) return false;     // they finish the fight first
            walkers.Add((id, slot, table.Next[slot].Position, c));
        }

        bool any = false;
        foreach (var (id, slot, at, c) in walkers)
        {
            var here = new Vector2(at.X, at.Z);
            var way = goal - here;
            float d = way.Length();
            if (d < within) continue;
            if (c.OrderQueue.Front is { Row: Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered } front
                && c.Running is { Row: Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered }
                && table.Next[slot].Task == (byte)Meitou.Simulation.Movement.CharacterTask.GoTo
                && KeepWalking(here, new Vector2(front.Point.X, front.Point.Z), goal, within))
                continue;
            var to = here + way * (MathF.Min(d, Leg) / d);
            any |= world.GiveOrder(id, Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, point: new Vector3(to.X, at.Y, to.Y)) != Meitou.Simulation.Player.OrderCheck.Gone;
        }

        return any;
    }

    /// <summary>The living members of a loaded squad.</summary>
    IEnumerable<(Meitou.Simulation.CharacterId Id, int Slot, Meitou.Simulation.CharacterCold Cold)> Members(int squad)
    {
        if (world.Platoons.Find(squad) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } sq) yield break;
        foreach (var id in sq.Members)
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Next[slot].Alive && world.Characters.Cold(slot) is { IsPlayer: false } c)
                yield return (id, slot, c);
    }

    static bool Fights(Meitou.Simulation.CharacterCold c) => c is { InCombat: true, Medical: not { Incapacitated: true } };

    /// <summary>Anyone of it fights or is attacked: a member on the march takes blows without fighting back, its order goes first.</summary>
    public bool Fighting(int squad) => Members(squad).Any(m => Fights(m.Cold) || UnderAttack(m.Slot, m.Cold));

    /// <summary>
    /// A bodyguard only joins in while the one it guards (or itself) has an attacker within arm's reach, so the band guards those who are
    /// attacked, or hunted by someone a member fights (a victim running away), each member the nearest of them. Somebody who merely fights
    /// won't do: with the band guarding a member who had run up to the attacker while the attacker went for another one, 12 of 15 stood
    /// beside the fight (live runs 2026-12-23). Only while nobody is after a member do they go to whoever fights.
    /// </summary>
    public void Defend(int squad)
    {
        var all = Members(squad).ToList();
        var fighting = all.Where(m => Fights(m.Cold)).ToList();
        var hunted = Hunted(fighting.Select(m => m.Slot));
        var needy = all.Where(m => UnderAttack(m.Slot, m.Cold) || hunted.Contains(m.Slot) && m.Cold.Medical is not { Incapacitated: true }).ToList();
        if (needy.Count == 0) needy = fighting;
        if (needy.Count == 0) return;

        foreach (var m in all)
        {
            var front = m.Cold.OrderQueue.Front;
            if (Fights(m.Cold) || needy.Any(n => n.Id == m.Id))
            {
                if (front?.Row == Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered) m.Cold.OrderQueue.Clear();
                continue;
            }

            if (m.Cold.Medical is { Incapacitated: true } || SquadRegistry.IsAnimal(m.Cold)) continue;
            if (front is { Row: Meitou.Data.Gameplay.Ai.TaskType.Bodyguard } && needy.Any(n => n.Id == front.Target)) continue;
            var at = world.Characters.Next[m.Slot].Position;
            world.GiveOrder(m.Id, Meitou.Data.Gameplay.Ai.TaskType.Bodyguard, needy.MinBy(n => Vector3.DistanceSquared(at, world.Characters.Next[n.Slot].Position)).Id);
        }
    }

    /// <summary>Someone who fights this member stands within arm's reach of it: the engine's own test for whether a bodyguard steps in.</summary>
    bool Attacked(int slot) => Meitou.Simulation.Bodies.CharacterFacts.UnderMeleeAttack(world, slot);

    bool UnderAttack(int slot, Meitou.Simulation.CharacterCold c) => c.Medical is not { Incapacitated: true } && Attacked(slot);

    /// <summary>The slots of those that the opponents of these fighters are after.</summary>
    HashSet<int> Hunted(IEnumerable<int> fighters)
    {
        if (world.SystemOf<Meitou.Simulation.Combat.CombatSystem>() is not { } combat) return [];
        var table = world.Characters;
        var hunted = new HashSet<int>();
        foreach (int slot in fighters)
        {
            var foe = combat.TargetOf(slot, table.Next[slot].Generation);
            if (foe.Slot < 0) continue;
            var after = combat.TargetOf(foe.Slot, foe.Generation);
            if (after.Slot >= 0 && table.Next[after.Slot].Generation == after.Generation) hunted.Add(after.Slot);
        }

        return hunted;
    }

    public void StandDown(int squad)
    {
        foreach (var m in Members(squad))
            if (m.Cold.OrderQueue.Front?.Row is Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered or Meitou.Data.Gameplay.Ai.TaskType.Bodyguard) m.Cold.OrderQueue.Clear();
    }

    /// <summary>For <c>dustlife squads</c>: each member's id, whether they fight, their order, what they do and where they are.</summary>
    public string Describe(int squad) => string.Join(" | ", Members(squad).Select(m => FormattableString.Invariant(
        $"{m.Id.Slot}.{m.Id.Generation}{(m.Cold.InCombat ? " FIGHTS" : "")}{(Attacked(m.Slot) ? " attacked" : "")}{(m.Cold.Medical is { Incapacitated: true } ? " down" : "")} order {m.Cold.OrderQueue.Front?.Row.ToString() ?? "none"}{(m.Cold.OrderQueue.Front is { Row: Meitou.Data.Gameplay.Ai.TaskType.Bodyguard } g ? $" of {g.Target.Slot}.{g.Target.Generation}" : "")} does {m.Cold.Running?.Row.ToString() ?? "-"} at {world.Characters.Next[m.Slot].Position.X:0},{world.Characters.Next[m.Slot].Position.Z:0}")));

    public void SetHeld(int squad, bool held) => PopulationSystem.HoldPlatoon(world, squad, DustlifeMod.Id, held);

    public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag)
    {
        if (faction < 0 || faction >= gameFaction.Count || gameFaction[faction] < 0) return Refuse($"faction {faction} has no game faction");
        int site = siteOfPlace.TryGetValue(home, out int s) ? s : siteOfPlace.Values.DefaultIfEmpty(-1).First();
        if (site < 0) return Refuse($"no game town for place {home}");
        int id = population.SpawnPlatoon(world, gameFaction[faction], template, site, at, 0, SpawnRing, 0L);
        if (id < 0) return Refuse($"the game would not spawn {template} at town {site}");
        if (world.Platoons.Find(id) is not { } platoon) return Refuse($"squad {id} not found after its spawn");
        LastRefusal = "";
        platoon.ModTag = tag;
        PopulationSystem.HoldPlatoon(world, id, DustlifeMod.Id, true);
        PopulationSystem.SendPlatoon(world, id, DustlifeMod.Id, goal);
        return id;
    }

    int Refuse(string why)
    {
        LastRefusal = why;
        return -1;
    }

    public void Send(int squad, Vector2 goal) => PopulationSystem.SendPlatoon(world, squad, DustlifeMod.Id, goal);

    public (bool Dead, int Size, Vector2 Pos)? Look(int squad) =>
        world.Platoons.Find(squad) is { } p ? (p.Dead, p.Size, p.Position) : null;

    public IEnumerable<(int Squad, string Tag)> Tagged() =>
        world.Platoons.All.Where(p => p.ModTag.StartsWith(Squads.TagPrefix, StringComparison.Ordinal)).Select(p => (p.Id, p.ModTag));
}
