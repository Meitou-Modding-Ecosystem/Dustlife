// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// What a placed town is now in the game: the override version it took (empty: its own record) and its holder's faction key.
/// </summary>
public readonly record struct TownVersion(string Version, string? Faction);

/// <summary>
/// Notices when the game changes a town (port step 5): an <c>override town</c> taking its place when its conditions come true (Esata
/// dies, and Stack becomes the Shek's), at its zone load on the 0.20 engine or at once with the off-screen overrides of newer ones. It
/// compares each place's town with what it saw last and, on a change, gives the place to the new version's holder and says so in the
/// news. A town that changes back is a change too. It works on every engine because it only reads the towns.
/// </summary>
public sealed class TownWatch
{
    readonly Dictionary<string, TownVersion> _seen = [];

    /// <summary>Switches seen and applied (a rule that never fires is a failed test).</summary>
    public long Switches { get; private set; }
    /// <summary>Switches whose new version keeps the same holder: counted, nothing changes hands (Shark's clan versions).</summary>
    public long SameHolder { get; private set; }

    /// <summary>
    /// Remembers the towns as they are, without acting (a new world, or a loaded one: its save already holds who holds what).
    /// </summary>
    public void Prime(IEnumerable<(string Key, TownVersion Now)> towns)
    {
        _seen.Clear();
        foreach (var (key, now) in towns) _seen[key] = now;
    }

    /// <summary>Zero-allocation site poll over <paramref name="data"/>.Sites returning the number of places that changed hands.</summary>
    internal int PollSites(World w, PopulationData data, IRelations rel, Dictionary<string, string?>? nestCache = null, Func<string, Place, int>? onFaction = null)
    {
        int changed = 0;
        var sites = data.Sites;
        for (int i = 0; i < sites.Count; i++)
        {
            var s = sites[i];
            if (s.InstanceId.Length == 0) continue;
            var now = new TownVersion(s.Replacement?.Id ?? "", GameSource.HolderOf(data, s, nestCache));
            if (!_seen.TryGetValue(s.InstanceId, out var was)) { _seen[s.InstanceId] = now; continue; }
            if (was == now) continue;
            _seen[s.InstanceId] = now;
            int id = w.FindPlace(s.InstanceId);
            if (id >= 0 && Apply(w, w.Places[id], now, rel, onFaction)) changed++;
        }

        return changed;
    }

    /// <summary>
    /// Compares the towns with what was seen last and applies each change to <paramref name="w"/>: the place's holder becomes the new
    /// version's faction (nobody when that faction is not in the world and <paramref name="onFaction"/> does not add it), its bands that
    /// are not the new holder's leave for home or the nearest place of theirs, and the news says it. Returns the places that changed.
    /// </summary>
    public List<int> Poll(World w, IEnumerable<(string Key, TownVersion Now)> towns, IRelations rel, Func<string, Place, int>? onFaction = null)
    {
        var changed = new List<int>();
        foreach (var (key, now) in towns)
        {
            if (!_seen.TryGetValue(key, out var was)) { _seen[key] = now; continue; }
            if (was == now) continue;
            _seen[key] = now;
            int id = w.FindPlace(key);
            if (id < 0) continue;
            if (Apply(w, w.Places[id], now, rel, onFaction)) changed.Add(id);
        }

        return changed;
    }

    /// <summary>False when the new version keeps the same holder (Shark's clan versions are all held by the Swampers): the switch is
    /// counted, and nothing changes hands, so no band is sent away and the news says nothing.</summary>
    bool Apply(World w, Place p, TownVersion now, IRelations rel, Func<string, Place, int>? onFaction)
    {
        int from = p.Owner;
        int to = now.Faction is null ? -1 : onFaction != null ? onFaction(now.Faction, p) : w.FindFaction(now.Faction);
        Switches++;
        if (to == from) { SameHolder++; return false; }
        p.Owner = to;
        foreach (var b in w.Bands)
        {
            if (!b.Alive || b.Faction == to || !w.Settled(b, p.Id)) continue;
            int home = w.Places.Where(x => x.Owner == b.Faction && x.Id != p.Id)
                .OrderBy(x => System.Numerics.Vector2.DistanceSquared(x.Pos, p.Pos)).Select(x => x.Id).DefaultIfEmpty(-1).First();
            if (home >= 0) { b.Home = home; w.Send(b, home, BandRole.Garrison); }
            else w.Kill(b);                                                  // nowhere left to go: the band breaks up
        }

        string fromName = from >= 0 ? w.Factions[from].Name : "nobody";
        if (to >= 0) w.Emit(EventType.Capture, to, from, p.Id, p.Pos, 3, "town_changed", p.Name, w.Factions[to].Name, fromName);
        else w.Emit(EventType.Lost, -1, from, p.Id, p.Pos, 3, "town_emptied", p.Name, fromName);
        _ = rel;
        return true;
    }
}
