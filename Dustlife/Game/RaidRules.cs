// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>
/// The raiders (setting "Minor faction raids"): minor factions that hit a bigger enemy's places near their own and go home again. They
/// never hold a place (user, 2026-12-27: "hit and leave, never hold"; no minor faction snowballs). Who raids whom is the game's own
/// relations: each pair is -100 in the game's records, and each target is in reach of the raiders' own places on the base map.
/// </summary>
public static class RaidRules
{
    public const string Name = "raids";
    public const string FlotsamNinjas = "49377-rebirth.mod", Berserkers = "42257-rebirth.mod", BandOfBones = "56595-Dialogue.mod";
    /// <summary>Placement keys of the lore targets, beside their names, so a renamed site keeps its rule.</summary>
    public const string RebirthPlaceKey = "11-Newwworld-INGAME", AdmagPlaceKey = "43-rebirth-INGAME";

    /// <summary>
    /// Flotsam Ninjas at the Holy Nation around Rebirth (8,200 units from the Flotsam Safehouse) and the two Holy Farms in reach: farms
    /// and mines only, never a town; at Rebirth a raid that beats the guards frees some of the Holy Nation's slaves. Berserkers at the
    /// Shek from the Berserker Village (Last Stand, the Great Fortress, the Old Frontlines); the Band of Bones at the Shek from the Exile
    /// Camp (the Shek Ruins, Squin, the Great Fortress), never Admag.
    /// </summary>
    public static RaidsConfig Config() => new()
    {
        Name = Name,
        Rules =
        [
            new() { Faction = FlotsamNinjas, Enemies = [Lore.HolyNation], Range = 23000, EveryHours = 96, PartySize = 2, StayHours = 3, NoBases = true,
                Prefer = ["Rebirth", RebirthPlaceKey], FreesAt = ["Rebirth", RebirthPlaceKey] },
            new() { Faction = Berserkers, Enemies = [Lore.Shek], Range = 26000, EveryHours = 120, PartySize = 1, StayHours = 3 },
            new() { Faction = BandOfBones, Enemies = [Lore.Shek], Range = 20000, EveryHours = 120, PartySize = 1, StayHours = 3, Never = ["Admag", AdmagPlaceKey] },
        ],
    };

    /// <summary>
    /// The squads a raid party becomes near the player, by faction: each one's own roaming squad, by record (the squad picker finds none
    /// for them).
    /// </summary>
    public static readonly Dictionary<string, string> Squads = new()
    {
        [FlotsamNinjas] = "50353-rebirth.mod",      // flotsam patrol
        [Berserkers] = "42258-rebirth.mod",         // Berserker squad
        [BandOfBones] = "56604-Dialogue.mod",       // Band of bones squad
    };
}
