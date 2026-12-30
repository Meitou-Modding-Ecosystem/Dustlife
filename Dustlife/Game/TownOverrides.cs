// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>What the game can do with town overrides and homeless garrisons for Dustlife (Meitou 0.40.0; a fake in tests).</summary>
public interface ITownOverrideHost
{
    /// <summary>The town's current override record id, or "" when on its base record.</summary>
    string CurrentVersion(int site);

    /// <summary>
    /// Finds a TOWN record for <paramref name="site"/> whose faction is <paramref name="factionKey"/>: "" for the town's own base record,
    /// an override TOWN id from its override chain, or null when the data has no version for that faction.
    /// </summary>
    string? FindOverrideForFaction(int site, string factionKey);

    /// <summary>Switches an unloaded town to <paramref name="townId"/> (null: back to its base record). False when loaded or refused.</summary>
    bool ApplyTownVersion(int site, string? townId);

    /// <summary>Holds or releases a town so zone loads and off-screen checks keep Dustlife's version (re-applied in <c>IWorldReady</c>).</summary>
    bool HoldTown(int site, bool held);

    /// <summary>The game faction index of an unloaded platoon, or -1 if unknown.</summary>
    int PlatoonFaction(int platoonId);

    /// <summary>Moves an unloaded homeless platoon to <paramref name="targetSite"/> as a guest during <c>ITownSwitchObserver.TownSwitched</c>.</summary>
    bool RehomePlatoon(int platoonId, int targetSite);
}

/// <summary>
/// One version of a town held by the faction that took it: its TOWN id, how many steps down the override chain it is (1: listed by the
/// town itself), its place in the search order, how many world-state conditions it has and how many of them do not hold now.
/// </summary>
public readonly record struct VersionCandidate(string Id, int Depth, int Order, int Conditions, int Unmet);

/// <summary>
/// Pushes Dustlife's off-screen conquests into Meitou 0.40.0's real town override system (<c>ApplyTownVersion</c>, <c>HoldTown</c>) and
/// rehomes defeated garrisons (<c>RehomePlatoon</c>) during <c>ITownSwitchObserver.TownSwitched</c> instead of letting them vanish.
/// </summary>
public sealed class TownOverrides
{
    const uint SaveMagic = 0x444C544F; // "DLTO"
    const int SaveVersion = 1;

    /// <summary>Pending overrides waiting for the town to be unloaded (placeKey -> target TOWN id, "" = base record).</summary>
    readonly SortedDictionary<string, string> _pending = new(StringComparer.Ordinal);
    /// <summary>Places whose town version Dustlife currently holds (re-applied via <c>HoldTown</c> in <c>IWorldReady</c>).</summary>
    readonly SortedSet<string> _held = new(StringComparer.Ordinal);

    int _applyingSite = -1;

    /// <summary>Counters for logs and tests.</summary>
    public long Queued, Applied, DeferredLoaded, Rehomed, RehomeRefused, ExternalSwitches;

    public IReadOnlyDictionary<string, string> Pending => _pending;
    public IReadOnlySet<string> Held => _held;

    /// <summary>
    /// Which version a taken town gets when the data has several for the same faction (Reactive World: four Holy Nation stages of the Hub,
    /// "takeover" and "Prosperous" of Stack). First a version the game itself would accept now (it has conditions and all hold): the one
    /// with the most, as the game picks. Else the one nearest the town's own record (the first stage, not a later one), then the one with
    /// the fewest conditions that do not hold (nearest the world as it is), then the fewest conditions, then the data's order. Null: none.
    /// </summary>
    public static string? PickVersion(IReadOnlyList<VersionCandidate> found)
    {
        if (found.Count == 0) return null;
        var live = found.Where(c => c.Conditions > 0 && c.Unmet == 0).ToList();
        if (live.Count > 0) return live.OrderByDescending(c => c.Conditions).ThenBy(c => c.Depth).ThenBy(c => c.Order).First().Id;
        return found.OrderBy(c => c.Depth).ThenBy(c => c.Unmet).ThenBy(c => c.Conditions).ThenBy(c => c.Order).First().Id;
    }

    public void Clear()
    {
        _pending.Clear();
        _held.Clear();
        _applyingSite = -1;
    }

    /// <summary>Re-applies <c>HoldTown(site, true)</c> for every Dustlife-held place after a save loads (<c>IWorldReady</c>).</summary>
    public void ReapplyHolds(Core.World war, ITownOverrideHost host, IReadOnlyDictionary<int, int> siteOfPlace)
    {
        foreach (string key in _held)
        {
            int placeId = war.FindPlace(key);
            if (placeId >= 0 && siteOfPlace.TryGetValue(placeId, out int site))
                host.HoldTown(site, true);
        }
    }

    /// <summary>
    /// Queues matching town overrides for newly conquered places, then attempts to apply all pending overrides to unloaded towns.
    /// </summary>
    public void Step(
        Core.World war,
        IReadOnlyList<WorldEvent> freshEvents,
        ITownOverrideHost host,
        IReadOnlyDictionary<int, int> siteOfPlace,
        Action<string>? log = null)
    {
        foreach (var e in freshEvents)
        {
            if (e.Type != EventType.Capture) continue;
            if (e.Key is "town_changed" or "town_emptied") continue;
            if (war.PlaceById(e.Place) is not { Real: true, PlayerOwned: false } p) continue;
            if (e.A < 0 || e.A >= war.Factions.Count || war.Factions[e.A].Fauna) continue;
            if (!siteOfPlace.TryGetValue(p.Id, out int site)) continue;

            string factionKey = war.Factions[e.A].Key;
            if (host.FindOverrideForFaction(site, factionKey) is not { } targetTownId) continue;
            _pending[p.Key] = targetTownId;
            Queued++;
        }

        foreach (var (key, targetTownId) in _pending.ToList())
        {
            int placeId = war.FindPlace(key);
            if (placeId < 0 || !siteOfPlace.TryGetValue(placeId, out int site))
            {
                _pending.Remove(key);
                continue;
            }

            if (host.CurrentVersion(site) == targetTownId)
            {
                _pending.Remove(key);
                _held.Add(key);
                host.HoldTown(site, true);
                continue;
            }

            _applyingSite = site;
            bool ok;
            try
            {
                ok = host.ApplyTownVersion(site, targetTownId.Length == 0 ? null : targetTownId);
            }
            finally
            {
                _applyingSite = -1;
            }

            if (ok)
            {
                _pending.Remove(key);
                _held.Add(key);
                host.HoldTown(site, true);
                Applied++;
                string verLabel = targetTownId.Length == 0 ? "original version" : targetTownId;
                log?.Invoke($"town takeover: {war.Places[placeId].Name} switched to {verLabel} off screen");
            }
            else
            {
                DeferredLoaded++;
            }
        }
    }

    /// <summary>
    /// Handles <c>ITownSwitchObserver.TownSwitched</c>: rehomes homeless unloaded platoons to their nearest friendly town.
    /// Returns true if Dustlife itself initiated this switch.
    /// </summary>
    public bool OnTownSwitched(
        Core.World war,
        int site,
        IReadOnlyList<int> homelessPlatoons,
        ITownOverrideHost host,
        IReadOnlyDictionary<int, int> siteOfPlace,
        IReadOnlyDictionary<int, int> placeOfSite,
        IReadOnlyList<int> gameFaction)
    {
        bool ours = site == _applyingSite;
        if (!ours) ExternalSwitches++;

        if (homelessPlatoons.Count > 0 && placeOfSite.TryGetValue(site, out int fromPlaceId) && war.PlaceById(fromPlaceId) is { } fromPlace)
        {
            foreach (int platoonId in homelessPlatoons)
            {
                int gameFac = host.PlatoonFaction(platoonId);
                int dustFac = FindDustlifeFaction(gameFaction, gameFac);
                if (dustFac < 0) { RehomeRefused++; continue; }

                int targetPlaceId = war.NearestOwnedPlace(fromPlace.Pos, dustFac, exclude: fromPlace.Id);
                if (targetPlaceId >= 0 && siteOfPlace.TryGetValue(targetPlaceId, out int targetSite) && host.RehomePlatoon(platoonId, targetSite))
                    Rehomed++;
                else
                    RehomeRefused++;
            }
        }

        return ours;
    }

    static int FindDustlifeFaction(IReadOnlyList<int> gameFaction, int gameFac)
    {
        if (gameFac < 0) return -1;
        for (int i = 0; i < gameFaction.Count; i++)
            if (gameFaction[i] == gameFac) return i;
        return -1;
    }

    public void Hash(ref Meitou.Simulation.StateHasher hasher)
    {
        hasher.Add(_pending.Count);
        foreach (var (k, v) in _pending)
        {
            hasher.Add(Meitou.Simulation.Rng.StableHash(k));
            hasher.Add(Meitou.Simulation.Rng.StableHash(v));
        }

        hasher.Add(_held.Count);
        foreach (string k in _held) hasher.Add(Meitou.Simulation.Rng.StableHash(k));
    }

    public void Write(Stream stream)
    {
        using var bw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        bw.Write(SaveMagic);
        bw.Write(SaveVersion);
        bw.Write(_pending.Count);
        foreach (var (k, v) in _pending) { bw.Write(k); bw.Write(v); }
        bw.Write(_held.Count);
        foreach (string k in _held) bw.Write(k);
    }

    public int Read(Stream stream)
    {
        _pending.Clear();
        _held.Clear();
        if (stream.Position >= stream.Length) return 0;

        using var br = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        uint magic = br.ReadUInt32();
        if (magic != SaveMagic) throw new InvalidDataException($"bad town override header 0x{magic:X8}");
        int version = br.ReadInt32();
        if (version != SaveVersion) throw new InvalidDataException($"unknown town override version {version}");

        int np = br.ReadInt32();
        if (np < 0 || np > 100000) throw new InvalidDataException($"bad pending overrides count {np}");
        var pending = new List<(string K, string V)>(np);
        for (int i = 0; i < np; i++) pending.Add((br.ReadString(), br.ReadString()));

        int nh = br.ReadInt32();
        if (nh < 0 || nh > 100000) throw new InvalidDataException($"bad held towns count {nh}");
        var held = new List<string>(nh);
        for (int i = 0; i < nh; i++) held.Add(br.ReadString());

        foreach (var (k, v) in pending) _pending[k] = v;
        foreach (string k in held) _held.Add(k);
        return pending.Count + held.Count;
    }

    public string Summary() =>
        $"town takeovers: {Applied} switched, {_pending.Count} waiting (loaded), {_held.Count} held, {Rehomed} garrisons rehomed ({RehomeRefused} homeless), {ExternalSwitches} vanilla switches seen";
}
