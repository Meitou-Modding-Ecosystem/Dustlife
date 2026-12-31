// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using System.Reflection;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// <see cref="IOccupationHost"/> on Meitou's <c>PopulationSystem</c> and <c>WithheldResidents</c> (0.50.0+, bound by cached reflection so
/// Dustlife still loads on Meitou 0.40.0–0.48.0). Serial phases only.
/// </summary>
public sealed class EngineOccupation(
    Meitou.Simulation.World world,
    PopulationData data,
    PopulationSystem population,
    EngineSquads squads,
    IReadOnlyList<int> gameFaction) : IOccupationHost
{
    static readonly Type? WithheldType = typeof(PopulationSystem).Assembly.GetType("Meitou.Simulation.Population.WithheldResidents", throwOnError: false);
    static readonly MethodInfo? WithholdMethod = WithheldType?.GetMethod("Withhold", BindingFlags.Public | BindingFlags.Static, [typeof(Meitou.Simulation.World), typeof(CharacterId), typeof(string)]);
    static readonly MethodInfo? ReleaseMethod = WithheldType?.GetMethod("Release", BindingFlags.Public | BindingFlags.Static, [typeof(Meitou.Simulation.World), typeof(string), typeof(int)]);

    readonly Dictionary<string, bool> _isShopCache = new(StringComparer.Ordinal);

    public bool CanWithhold => WithholdMethod != null && ReleaseMethod != null;

    public int GameOwner(int site)
    {
        if (site < 0 || site >= data.Sites.Count) return -1;
        string? f = data.Sites[site].Town.Faction;
        return string.IsNullOrEmpty(f) ? -1 : data.Relations.IndexOf(f);
    }

    public bool SiteLoaded(int site) => site >= 0 && site < data.Sites.Count && world.Fixtures.IsRegistered(site);

    public int WithholdDefeated(int site, int defeatedGameFaction)
    {
        if (WithholdMethod == null || site < 0 || defeatedGameFaction < 0) return 0;
        int withheld = 0;
        foreach (var sq in world.Squads.All.ToList())
        {
            if (sq.Town != site || sq.Faction != defeatedGameFaction || IsShop(sq.TemplateId)) continue;
            foreach (var member in sq.Members.ToList())
                if (WithholdMethod.Invoke(null, [world, member, DustlifeMod.Id]) is true) withheld++;
        }

        return withheld;
    }

    public int ReleaseWithheld(int site) =>
        ReleaseMethod?.Invoke(null, [world, DustlifeMod.Id, site]) is int n ? n : 0;

    public int Spawn(int faction, string template, int site, Vector2 at, string tag)
    {
        if (faction < 0 || faction >= gameFaction.Count || gameFaction[faction] < 0) return -1;
        if (site < 0 || site >= data.Sites.Count) return -1;
        int id = population.SpawnPlatoon(world, gameFaction[faction], template, site, at, 0, EngineSquads.SpawnRing, 0L);
        if (id < 0 || world.Platoons.Find(id) is not { } platoon) return -1;
        platoon.ModTag = tag;
        PopulationSystem.HoldPlatoon(world, id, DustlifeMod.Id, true);
        PopulationSystem.SendPlatoon(world, id, DustlifeMod.Id, at);
        return id;
    }

    public (bool Dead, bool Loaded, Vector2 Pos)? Look(int squad) =>
        world.Platoons.Find(squad) is { } p ? (p.Dead, p.State != PlatoonState.Unloaded, p.Position) : null;

    public bool Despawn(int squad) => population.DespawnPlatoon(world, squad);

    public void ReleaseSquad(int squad) => PopulationSystem.HoldPlatoon(world, squad, DustlifeMod.Id, false);

    public IEnumerable<(int Squad, string Tag)> Tagged() =>
        world.Platoons.All.Where(p => p.ModTag.StartsWith(Occupation.TagPrefix, StringComparison.Ordinal)).Select(p => (p.Id, p.ModTag));

    public bool Gather(int squad, Vector2 at, float loose) => squads.Gather(squad, at, loose);

    public bool Fighting(int squad) => squads.Fighting(squad);

    public void Defend(int squad) => squads.Defend(squad);

    public void StandDown(int squad) => squads.StandDown(squad);

    bool IsShop(string templateId)
    {
        if (string.IsNullOrEmpty(templateId)) return false;
        if (_isShopCache.TryGetValue(templateId, out bool shop)) return shop;
        shop = data.Db.Find(templateId) is { } rec
            && Meitou.Data.World.ResidentHomes.IsTemplate(rec)
            && SquadTemplate.From(rec) is var t
            && (t.IsTrader || t.Vendors.Count > 0);
        _isShopCache[templateId] = shop;
        return shop;
    }
}
