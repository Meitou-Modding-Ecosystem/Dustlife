// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// <see cref="ITownOverrideHost"/> on Meitou 0.40.0's <c>PopulationSystem</c> (<c>ApplyTownVersion</c>, <c>HoldTown</c>,
/// <c>RehomePlatoon</c>). Serial phases only.
/// </summary>
public sealed class EngineTownOverrides(Meitou.Simulation.World world, PopulationData data, PopulationSystem population) : ITownOverrideHost
{
    public string CurrentVersion(int site) =>
        site >= 0 && site < data.Sites.Count ? data.Sites[site].Replacement?.Id ?? "" : "";

    public string? FindOverrideForFaction(int site, string factionKey)
    {
        if (site < 0 || site >= data.Sites.Count) return null;
        var baseRecord = data.Sites[site].Record;
        if (string.Equals(baseRecord.Faction, factionKey, StringComparison.Ordinal)) return "";

        var visited = new HashSet<string>(StringComparer.Ordinal) { baseRecord.Id };
        var queue = new Queue<TownData>();
        queue.Enqueue(baseRecord);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var link in current.OverrideTown)
            {
                if (string.IsNullOrEmpty(link.Id) || !visited.Add(link.Id)) continue;
                if (data.Db.Find(link.Id) is not { } rec) continue;
                var candidate = TownData.From(rec);
                if (string.Equals(candidate.Faction, factionKey, StringComparison.Ordinal)) return candidate.Id;
                queue.Enqueue(candidate);
            }
        }

        return null;
    }

    public bool ApplyTownVersion(int site, string? townId) => population.ApplyTownVersion(world, site, townId);

    public bool HoldTown(int site, bool held) => population.HoldTown(site, held);

    public int PlatoonFaction(int platoonId) => world.Platoons.Find(platoonId)?.Faction ?? -1;

    public bool RehomePlatoon(int platoonId, int targetSite) => population.RehomePlatoon(world, platoonId, targetSite);
}
