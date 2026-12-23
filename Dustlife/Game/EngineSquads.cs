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
public sealed class EngineSquads(Meitou.Simulation.World world, PopulationSystem population, int[] gameFaction, IReadOnlyDictionary<int, int> siteOfPlace)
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

    public bool March(int squad, Vector2 goal)
    {
        if (world.Platoons.Find(squad) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } sq) return false;
        var table = world.Characters;
        var walkers = new List<(Meitou.Simulation.CharacterId Id, Vector3 At)>();
        foreach (var id in sq.Members)
        {
            if (!table.TryResolveNext(id, out int slot) || !table.Next[slot].Alive || table.Cold(slot) is not { } c) continue;
            if (c.InCombat) return false;                      // they finish the fight first
            walkers.Add((id, table.Next[slot].Position));
        }

        bool any = false;
        foreach (var (id, at) in walkers)
        {
            var here = new Vector2(at.X, at.Z);
            var way = goal - here;
            float d = way.Length();
            if (d < 50) continue;
            var to = here + way * (MathF.Min(d, Leg) / d);
            any |= world.GiveOrder(id, Meitou.Data.Gameplay.Ai.TaskType.MoveCusOrdered, point: new Vector3(to.X, at.Y, to.Y)) != Meitou.Simulation.Player.OrderCheck.Gone;
        }

        return any;
    }

    public void SetHeld(int squad, bool held) => PopulationSystem.HoldPlatoon(world, squad, DustlifeMod.Id, held);

    public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag)
    {
        if (faction < 0 || faction >= gameFaction.Length || gameFaction[faction] < 0) return Refuse($"faction {faction} has no game faction");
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
