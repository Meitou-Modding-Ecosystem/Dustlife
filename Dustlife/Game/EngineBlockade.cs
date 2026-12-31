// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;

namespace Dustlife.Game;

/// <summary>
/// <see cref="IBlockadeHost"/> on Meitou's orders (<c>World.GiveOrder</c>: the walk-up-and-talk row the gate guards use, the attack row),
/// its speech bubbles (<c>DialogueSystem.Say</c>), the squad memory's temporary enemy flag (that squad only, fading by itself) and the
/// inventories. Serial phases only.
/// </summary>
public sealed class EngineBlockade(Meitou.Simulation.World world, DialogueSystem dialogue, Func<IReadOnlySet<int>> playerFactions) : IBlockadeHost
{
    /// <summary>Raw food (an item's function): eaten as it is, though no meal.</summary>
    const int RawFood = 15;

    public static long Key(CharacterId id) => ((long)id.Slot << 32) | (uint)id.Generation;

    static CharacterId Id(long key) => new((int)(key >> 32), (int)(uint)key);

    static bool Food(ItemInstance item) => item.IsFood || item.ItemFunction == RawFood;

    IEnumerable<(CharacterId Id, Vector2 Pos, CharacterCold Cold)> PlayersNear(Vector2 at, float radius)
    {
        var clans = playerFactions();
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { } c || !clans.Contains(c.Faction)) continue;
            var p = table.Next[s].Position;
            var pos = new Vector2(p.X, p.Z);
            if (Vector2.DistanceSquared(pos, at) <= radius * radius) yield return (table.IdOf(s), pos, c);
        }
    }

    public IReadOnlyList<Carrier> Carriers(Vector2 at, float radius)
    {
        var found = new List<Carrier>();
        foreach (var (id, pos, cold) in PlayersNear(at, radius))
        {
            int food = cold.Inventory?.All().Where(Food).Sum(i => Math.Max(1, i.Quantity)) ?? 0;
            if (food > 0) found.Add(new Carrier(Key(id), pos, food));
        }

        found.Sort((a, b) => Vector2.DistanceSquared(a.Pos, at).CompareTo(Vector2.DistanceSquared(b.Pos, at)));
        return found;
    }

    /// <summary>The squad's people who can act, the first of them its leader for this.</summary>
    List<CharacterId> Able(int squad)
    {
        var able = new List<CharacterId>();
        if (world.Platoons.Find(squad) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } sq) return able;
        var table = world.Characters;
        foreach (var id in sq.Members)
            if (table.TryResolveNext(id, out int slot) && table.Next[slot].Alive && table.Cold(slot) is { Medical: not { Incapacitated: true } }) able.Add(id);
        return able;
    }

    public long Challenge(int squad, long carrier, string line)
    {
        var able = Able(squad);
        if (able.Count == 0) return -1;
        var leader = able[0];
        var target = Id(carrier);
        // the gate guards' own row: walk up, then the talk opens if this squad has one; when the row is refused the leader still walks over
        if (world.GiveOrder(leader, TaskType.SeekAndTalkAndSendSignal, target: target) == OrderCheck.Gone
            && world.Characters.TryResolveNext(target, out int slot))
            world.GiveOrder(leader, TaskType.MoveCusOrdered, point: world.Characters.Next[slot].Position);
        dialogue.Say(world, leader, line, 8);
        return Key(leader);
    }

    public int TakeFood(int squad, Vector2 at, float radius)
    {
        var able = Able(squad);
        Inventory? to = able.Count > 0 && world.Characters.TryResolveNext(able[0], out int ls) ? world.Characters.Cold(ls)?.Inventory : null;
        int taken = 0;
        foreach (var (_, _, cold) in PlayersNear(at, radius))
        {
            if (cold.Inventory is not { } inv) continue;
            foreach (var item in inv.All().Where(Food).ToList())
            {
                if (!inv.Remove(item)) continue;
                taken += Math.Max(1, item.Quantity);
                to?.Add(item);                                            // what does not fit the leader's bags is gone
            }
        }

        return taken;
    }

    public void Attack(int squad, Vector2 at, float radius, string line)
    {
        var able = Able(squad);
        if (able.Count == 0 || world.Platoons.Find(squad) is not { SquadId: >= 0 } p) return;
        var targets = PlayersNear(at, radius).Select(x => x.Id).ToList();
        foreach (var t in targets) dialogue.Memory.Flag(world, p.SquadId, t, MemoryTag.TempEnemy);
        if (targets.Count > 0)
            for (int i = 0; i < able.Count; i++)
                world.GiveOrder(able[i], TaskType.UnprovokedFocusedMeleeAttack, target: targets[i % targets.Count]);
        dialogue.Say(world, able[0], line, 6);
    }

    public void Say(int squad, string line)
    {
        var able = Able(squad);
        if (able.Count > 0) dialogue.Say(world, able[0], line, 5);
    }
}
