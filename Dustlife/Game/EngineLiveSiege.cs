// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace Dustlife.Game;

/// <summary><see cref="ILiveSiegeHost"/> on Meitou's character table: alive, not down, near the town. Serial phases only.</summary>
public sealed class EngineLiveSiege(Meitou.Simulation.World world, IReadOnlyList<int> gameFaction, Func<IReadOnlySet<int>> playerFactions) : ILiveSiegeHost
{
    public int Standing(int faction, Vector2 at, float radius)
    {
        int game = faction >= 0 && faction < gameFaction.Count ? gameFaction[faction] : -1;
        if (game < 0 || playerFactions().Contains(game)) return 0;
        var table = world.Characters;
        int n = 0;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: not { Incapacitated: true } } c || c.Faction != game) continue;
            var p = table.Next[s].Position;
            if (Vector2.DistanceSquared(new Vector2(p.X, p.Z), at) <= radius * radius) n++;
        }

        return n;
    }

    /// <summary>
    /// The player's own people (every clan's) on their feet within <paramref name="radius"/> of <paramref name="at"/>, without those whose
    /// lasting id is in <paramref name="leaveOut"/> (a town's residents who are no guards).
    /// </summary>
    public int StandingPlayers(Vector2 at, float radius, IReadOnlySet<ulong>? leaveOut = null)
    {
        var clans = playerFactions();
        var table = world.Characters;
        int n = 0;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: not { Incapacitated: true } } c || !clans.Contains(c.Faction)) continue;
            if (leaveOut != null && c.LastingId.Value != 0 && leaveOut.Contains(c.LastingId.Value)) continue;
            var p = table.Next[s].Position;
            if (Vector2.DistanceSquared(new Vector2(p.X, p.Z), at) <= radius * radius) n++;
        }

        return n;
    }

    public int StandingOf(int squad, Vector2 at, float radius)
    {
        if (world.Platoons.Find(squad) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } sq) return 0;
        var table = world.Characters;
        int n = 0;
        foreach (var id in sq.Members)
        {
            if (!table.TryResolveNext(id, out int slot) || !table.Next[slot].Alive || table.Cold(slot) is not { Medical: not { Incapacitated: true } }) continue;
            var at3 = table.Next[slot].Position;
            if (Vector2.DistanceSquared(new Vector2(at3.X, at3.Z), at) <= radius * radius) n++;
        }

        return n;
    }
}
