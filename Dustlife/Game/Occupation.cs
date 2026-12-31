// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Globalization;
using System.Numerics;
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>What the game can do for occupying garrisons in conquered towns that have no matching town override (fake in tests).</summary>
public interface IOccupationHost
{
    /// <summary>The game faction index that currently owns <paramref name="site"/> in the game's town record (-1 if none).</summary>
    int GameOwner(int site);

    /// <summary>Whether <paramref name="site"/> is currently loaded in the world.</summary>
    bool SiteLoaded(int site);

    /// <summary>Whether the running Meitou exposes <c>WithheldResidents</c> (0.50.0+).</summary>
    bool CanWithhold { get; }

    /// <summary>Withholds non-shop town residents of <paramref name="defeatedGameFaction"/> at loaded <paramref name="site"/>. Returns count withheld.</summary>
    int WithholdDefeated(int site, int defeatedGameFaction);

    /// <summary>Releases all Dustlife-withheld residents at <paramref name="site"/>. Returns count released.</summary>
    int ReleaseWithheld(int site);

    /// <summary>Spawns an occupying squad of <paramref name="template"/> for Dustlife faction <paramref name="faction"/> at <paramref name="site"/>.</summary>
    int Spawn(int faction, string template, int site, Vector2 at, string tag);

    /// <summary>Whether <paramref name="squad"/> is alive and loaded, or null if gone.</summary>
    (bool Dead, bool Loaded, Vector2 Pos)? Look(int squad);

    /// <summary>Removes an unloaded occupying squad from the game.</summary>
    bool Despawn(int squad);

    /// <summary>Releases hold on a loaded occupying squad whose occupation ended.</summary>
    void ReleaseSquad(int squad);

    /// <summary>All platoons carrying an occupation tag (<see cref="Occupation.TagPrefix"/>).</summary>
    IEnumerable<(int Squad, string Tag)> Tagged();

    /// <summary>Keeps a loaded occupying squad gathered inside the town.</summary>
    bool Gather(int squad, Vector2 at, float loose);

    /// <summary>Whether anyone of a loaded occupying squad is fighting or under attack.</summary>
    bool Fighting(int squad);

    /// <summary>Has the loaded occupying squad defend its attacked members.</summary>
    void Defend(int squad);

    /// <summary>Clears Dustlife's orders from a loaded occupying squad.</summary>
    void StandDown(int squad);
}

/// <summary>
/// Closes the "conquest on paper" gap for towns that change hands in Dustlife's war but have no matching <c>OverrideTown</c> record in the
/// game's data (or while off-screen town takeovers are off). When a conquered town's physical owner in the game differs from its war owner:
/// (1) on Meitou 0.50.0+ the defeated owner's non-shop guards/residents are withheld via <c>WithheldResidents</c> while the town is loaded
/// (never killed or despawned, and returned at once if the old owner retakes the town); and (2) when the player's people come near, the
/// winning faction posts a real occupying guard squad inside the town.
/// </summary>
public sealed class Occupation
{
    public const string TagPrefix = "dustlife-occ:";
    public float NearRadius = 7000, MinRadius = 2000, GiveBackRadius = 9000, GatherLoose = 700;
    public int MaxSquads = 4;

    readonly Dictionary<int, (int Squad, int Faction)> _garrison = [];
    readonly HashSet<int> _withheldSites = [];
    readonly Dictionary<int, int> _calm = [];
    bool _relinked;

    public long Spawned, Despawned, Withheld, Released, Gathered;

    public IReadOnlyDictionary<int, (int Squad, int Faction)> Garrisons => _garrison;
    public IReadOnlySet<int> WithheldSites => _withheldSites;

    public static string TagOf(int placeId, int factionId) =>
        FormattableString.Invariant($"{TagPrefix}{placeId}:{factionId}");

    public static bool TryParseTag(string tag, out int placeId, out int factionId)
    {
        placeId = factionId = -1;
        if (!tag.StartsWith(TagPrefix, StringComparison.Ordinal)) return false;
        var rest = tag.AsSpan(TagPrefix.Length);
        int sep = rest.IndexOf(':');
        if (sep <= 0 || sep >= rest.Length - 1) return false;
        return int.TryParse(rest[..sep], NumberStyles.None, CultureInfo.InvariantCulture, out placeId)
            && int.TryParse(rest[(sep + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out factionId);
    }

    public void Clear()
    {
        _garrison.Clear();
        _withheldSites.Clear();
        _calm.Clear();
        _relinked = false;
    }

    /// <summary>
    /// Syncs withheld residents and occupying guard squads against <paramref name="war"/>'s current place owners.
    /// </summary>
    public void Sync(
        Core.World war,
        IOccupationHost host,
        IReadOnlyDictionary<int, int> siteOfPlace,
        IReadOnlyList<int> gameFaction,
        Func<string, string?> templateForFaction,
        IReadOnlyList<Vector2> players)
    {
        if (!_relinked) Relink(war, host, siteOfPlace, gameFaction);

        var occupiedSites = new HashSet<int>();
        foreach (var p in war.Places)
        {
            if (!NeedsOccupation(war, p, siteOfPlace, gameFaction, host, out int site, out int gameOwner))
            {
                if (_garrison.TryGetValue(p.Id, out var old)) Dismiss(host, p.Id, old.Squad);
                continue;
            }

            occupiedSites.Add(site);

            // Withhold the defeated faction's non-shop guards while the site is loaded.
            if (host.CanWithhold && gameOwner >= 0 && host.SiteLoaded(site))
            {
                int taken = host.WithholdDefeated(site, gameOwner);
                if (taken > 0) Withheld += taken;
                _withheldSites.Add(site);
            }

            // Track or spawn the winner's real occupying guard squad when the player is near.
            float dist = players.Count > 0 ? players.Min(pl => Vector2.Distance(pl, p.Pos)) : float.MaxValue;
            if (_garrison.TryGetValue(p.Id, out var cur))
            {
                if (cur.Faction != p.Owner)
                {
                    Dismiss(host, p.Id, cur.Squad);
                }
                else if (host.Look(cur.Squad) is not { Dead: false } state)
                {
                    _garrison.Remove(p.Id);
                    _calm.Remove(p.Id);
                }
                else if (dist > GiveBackRadius && !state.Loaded && host.Despawn(cur.Squad))
                {
                    _garrison.Remove(p.Id);
                    _calm.Remove(p.Id);
                    Despawned++;
                }
                continue;
            }

            if (_garrison.Count >= MaxSquads || dist > NearRadius || dist < MinRadius) continue;
            string? template = templateForFaction(war.Factions[p.Owner].Key);
            if (string.IsNullOrEmpty(template)) continue;
            int squad = host.Spawn(p.Owner, template, site, p.Pos, TagOf(p.Id, p.Owner));
            if (squad >= 0)
            {
                _garrison[p.Id] = (squad, p.Owner);
                Spawned++;
            }
        }

        // Release withheld residents at any town that is no longer occupied (retaken by original owner or switched via override).
        foreach (int site in _withheldSites.Where(s => !occupiedSites.Contains(s)).ToList())
        {
            _withheldSites.Remove(site);
            if (host.CanWithhold) Released += host.ReleaseWithheld(site);
        }
    }

    /// <summary>Keeps loaded occupying squads inside their town and defending together when attacked (called on SteerTicks).</summary>
    public void Steer(Core.World war, IOccupationHost host)
    {
        foreach (int gone in _calm.Keys.Where(k => !_garrison.ContainsKey(k)).ToList()) _calm.Remove(gone);
        foreach (var (placeId, (squad, _)) in _garrison.ToList())
        {
            if (war.PlaceById(placeId) is not { } p) continue;
            if (host.Look(squad) is not { Dead: false, Loaded: true }) { _calm.Remove(placeId); continue; }
            if (host.Fighting(squad))
            {
                _calm[placeId] = Squads.CalmSteers;
                host.Defend(squad);
            }
            else if (_calm.TryGetValue(placeId, out int left))
            {
                if (left > 1) { _calm[placeId] = left - 1; continue; }
                _calm.Remove(placeId);
                host.StandDown(squad);
                if (host.Gather(squad, p.Pos, GatherLoose)) Gathered++;
            }
            else if (host.Gather(squad, p.Pos, GatherLoose))
            {
                Gathered++;
            }
        }
    }

    /// <summary>Called when a town loads so defeated guards are withheld right away without waiting for the next war step.</summary>
    public void OnSiteLoaded(Core.World war, IOccupationHost host, int site, IReadOnlyDictionary<int, int> placeOfSite, IReadOnlyList<int> gameFaction)
    {
        if (!host.CanWithhold || !placeOfSite.TryGetValue(site, out int placeId) || war.PlaceById(placeId) is not { } p) return;
        int winnerGame = p.Owner >= 0 && p.Owner < gameFaction.Count ? gameFaction[p.Owner] : -1;
        int gameOwner = host.GameOwner(site);
        if (!p.Real || p.PlayerOwned || p.Kind is not (PlaceKind.Base or PlaceKind.Resource)) return;
        if (winnerGame < 0 || war.Factions[p.Owner].Fauna || gameOwner == winnerGame || gameOwner < 0) return;

        int taken = host.WithholdDefeated(site, gameOwner);
        if (taken > 0) Withheld += taken;
        _withheldSites.Add(site);
    }

    void Relink(Core.World war, IOccupationHost host, IReadOnlyDictionary<int, int> siteOfPlace, IReadOnlyList<int> gameFaction)
    {
        _relinked = true;
        _garrison.Clear();
        foreach (var (squad, tag) in host.Tagged())
        {
            if (!TryParseTag(tag, out int placeId, out int factionId)) continue;
            if (war.PlaceById(placeId) is { } p && p.Owner == factionId
                && NeedsOccupation(war, p, siteOfPlace, gameFaction, host, out _, out _)
                && !_garrison.ContainsKey(placeId))
            {
                _garrison[placeId] = (squad, factionId);
            }
            else
            {
                DismissSquad(host, squad);
            }
        }
    }

    static bool NeedsOccupation(
        Core.World war,
        Place p,
        IReadOnlyDictionary<int, int> siteOfPlace,
        IReadOnlyList<int> gameFaction,
        IOccupationHost host,
        out int site,
        out int gameOwner)
    {
        site = -1;
        gameOwner = -1;
        if (!p.Real || p.PlayerOwned || p.Kind is not (PlaceKind.Base or PlaceKind.Resource)) return false;
        if (p.Owner < 0 || p.Owner >= war.Factions.Count || war.Factions[p.Owner].Fauna) return false;
        if (p.Owner >= gameFaction.Count || gameFaction[p.Owner] < 0) return false;
        if (!siteOfPlace.TryGetValue(p.Id, out site)) return false;
        gameOwner = host.GameOwner(site);
        return gameOwner != gameFaction[p.Owner];
    }

    void Dismiss(IOccupationHost host, int placeId, int squad)
    {
        _garrison.Remove(placeId);
        _calm.Remove(placeId);
        DismissSquad(host, squad);
    }

    void DismissSquad(IOccupationHost host, int squad)
    {
        if (host.Look(squad) is not { Dead: false } s) return;
        if (!s.Loaded && host.Despawn(squad)) { Despawned++; return; }
        host.ReleaseSquad(squad);
    }

    public string Report() =>
        $"occupying guards: {_garrison.Count} active ({Spawned} posted, {Despawned} stood down), {_withheldSites.Count} towns with old guards held back ({Withheld} withheld, {Released} returned)";
}
