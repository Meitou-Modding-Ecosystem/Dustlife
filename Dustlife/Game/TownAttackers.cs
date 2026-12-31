// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Modules;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// Who can march on a player's town, and with which of the game's squads. The big three send a patrol-sized army squad (the Holy Army
/// force their own war uses is up to 58 people). The slavers send slave hunters. The Cannibals and the Southern Hive, enemies of every
/// player from the start, reach only what is near them. Everyone else stays home (user, 2026-12-29): the Fishmen and the Skeleton Legion
/// have no reason to cross the map, and bandits already raid a base in the game itself.
/// </summary>
public static class TownAttackers
{
    public const float Far = 60000, Near = 30000;

    static readonly (string Faction, string Squad, float Reach)[] Known =
    [
        (Lore.HolyNation, "1406-gamedata.base", Far),                    // Holy Army Patrol, 17
        (Lore.UnitedCities, "1127-gamedata.base", Far),                  // Empire army, 16
        (Lore.Shek, "64238-Dialogue.mod", Far),                          // Shek base attack medium, 9
        (Lore.SlaveTraders, "18919-gamedata.base", Far),                 // slave hunters, 8
        (MinorTheatres.Cannibals, "2605-gamedata.base", Near),           // Cannibal raid 1, 25
        ("56777-Dialogue.mod", "99119-Dialogue.mod", Near),              // Southern Hive: south hive patrol w/ gorillos, 9
    ];

    /// <summary>The attackers whose squad is usable in this game's data, by faction key.</summary>
    public static Dictionary<string, (string Squad, int People, float Reach)> Find(PopulationData data, bool modded)
    {
        var found = new Dictionary<string, (string, int, float)>(StringComparer.Ordinal);
        foreach (var (faction, squad, reach) in Known)
            if (data.FactionIndex(faction) >= 0 && GameSource.UsableSquad(data, squad)) found[faction] = (squad, People(data, squad), reach);
        if (!modded) return found;
        foreach (string key in GameSource.ModdedWarFactions(data, GameSource.Factions(data)))
            if (!found.ContainsKey(key) && GameSource.WarTemplates(data, key) is { } t) found[key] = (t.Invader, People(data, t.Invader), Far);
        return found;
    }

    static int People(PopulationData data, string squad) => GameSource.WarSquadSize(SquadTemplate.From(data.Db.Find(squad)!));
}
