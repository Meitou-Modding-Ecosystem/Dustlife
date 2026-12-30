// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Factions;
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

        // every version of the town held by that faction, with how far down the override chain it is and how its own world-state
        // conditions stand now; TownOverrides.PickVersion chooses (a mod such as Reactive World gives one faction several story stages)
        var states = population.States;
        var found = new List<VersionCandidate>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { baseRecord.Id };
        var queue = new Queue<(TownData Town, int Depth)>();
        queue.Enqueue((baseRecord, 0));

        while (queue.Count > 0)
        {
            var (current, depth) = queue.Dequeue();
            foreach (var link in current.OverrideTown)
            {
                if (string.IsNullOrEmpty(link.Id) || !visited.Add(link.Id)) continue;
                if (data.Db.Find(link.Id) is not { } rec) continue;
                var candidate = TownData.From(rec);
                if (string.Equals(candidate.Faction, factionKey, StringComparison.Ordinal))
                {
                    var gates = candidate.WorldState.Where(w => data.Db.Find(w.Id) is { Type: FcsRecordType.WorldEventState }).DistinctBy(w => w.Id).ToList();
                    int unmet = gates.Count(w => !IWorldStates.Passes(states, data.Db, w.Id, w.V0));
                    found.Add(new VersionCandidate(candidate.Id, depth + 1, found.Count, gates.Count, unmet));
                }
                queue.Enqueue((candidate, depth + 1));
            }
        }

        return TownOverrides.PickVersion(found);
    }

    public bool ApplyTownVersion(int site, string? townId) => population.ApplyTownVersion(world, site, townId);

    public bool HoldTown(int site, bool held) => population.HoldTown(site, held);

    public int PlatoonFaction(int platoonId) => world.Platoons.Find(platoonId)?.Faction ?? -1;

    public bool RehomePlatoon(int platoonId, int targetSite) => population.RehomePlatoon(world, platoonId, targetSite);
}
