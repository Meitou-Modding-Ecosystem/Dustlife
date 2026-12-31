// Dustlife (A-Life for Kenshi) for Meitou: immutable map view of the war. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>An active siege in a <see cref="DustlifeView"/> snapshot.</summary>
public sealed record SiegeView(
    int PlaceId,
    string PlaceName,
    float X,
    float Z,
    string HolderKey,
    string HolderName,
    string BesiegerKey,
    string BesiegerName,
    int BesiegerBands,
    double HoldsHours = -1,
    double StayHours = -1);

/// <summary>A planned attack the player knows of in a <see cref="DustlifeView"/> snapshot.</summary>
public sealed record PlanView(string FromName, string TargetName, float X, float Z, string FactionKey, string FactionName, string HolderName, int Bands, double InHours);

/// <summary>A marching warband in a <see cref="DustlifeView"/> snapshot.</summary>
public sealed record BandView(
    int Id,
    float X,
    float Z,
    string FactionKey,
    string FactionName,
    BandRole Role,
    int Size,
    string LeaderName,
    string TargetName,
    bool LiveSquad);

/// <summary>A place that changed hands from its starting holder in a <see cref="DustlifeView"/> snapshot.</summary>
public sealed record FlippedPlaceView(
    int PlaceId,
    string PlaceName,
    float X,
    float Z,
    PlaceKind Kind,
    string HolderKey,
    string HolderName,
    string OrigHolderName);

/// <summary>
/// Immutable, read-only snapshot of Dustlife's war for the world map (<see cref="DustlifeMapUi"/>).
/// Built on the simulation thread after each war step and published via a volatile reference, so the host thread reads a consistent view
/// without touching <see cref="Core.World"/> (works on Meitou 0.21.0+).
/// </summary>
public sealed partial class DustlifeView
{
    static volatile DustlifeView? s_current;
    static volatile bool s_inSnapshots;

    public static DustlifeView? Current => s_current;

    internal static void Publish(DustlifeView? view) => s_current = view;

    /// <summary>Said once by Dustlife.Net: the view now travels in the game's snapshots, in single player too, and from a server to its players.</summary>
    public static void InSnapshots() => s_inSnapshots = true;

    /// <summary>
    /// The war to show for a snapshot with these <paramref name="extras"/>: the view it carries (a joined player's comes from the server).
    /// This machine's own last view only where snapshots don't carry it, so a joined game never shows an earlier single-player war.
    /// </summary>
    public static DustlifeView? In(IReadOnlyList<object> extras)
    {
        for (int i = 0; i < extras.Count; i++)
            if (extras[i] is DustlifeView view) return view;
        return s_inSnapshots ? null : s_current;
    }

    public double Hours { get; init; }
    public IReadOnlyList<SiegeView> Sieges { get; init; } = [];
    public IReadOnlyList<PlanView> Plans { get; init; } = [];
    public IReadOnlyList<BandView> Marching { get; init; } = [];
    public IReadOnlyList<FlippedPlaceView> Flipped { get; init; } = [];

    /// <summary>Captures active sieges, marching warbands, and conquered places from <paramref name="war"/>.</summary>
    public static DustlifeView Capture(Core.World war)
    {
        var siegeMap = new Dictionary<int, (int Faction, int Count)>();
        var marching = new List<BandView>();

        foreach (var b in war.Bands)
        {
            if (!b.Alive || b.Faction < 0 || b.Faction >= war.Factions.Count) continue;
            var f = war.Factions[b.Faction];
            if (f.Fauna) continue;

            if (b.State == BandState.Siege && b.Target >= 0)
            {
                if (siegeMap.TryGetValue(b.Target, out var cur))
                    siegeMap[b.Target] = (cur.Faction, cur.Count + 1);
                else
                    siegeMap[b.Target] = (b.Faction, 1);
            }
            else if (b.State == BandState.Moving && b.Role is BandRole.Invader or BandRole.Patrol or BandRole.Traveller)
            {
                string target = war.PlaceById(b.Target)?.Name ?? "";
                string leader = b.Leader.Name;
                marching.Add(new BandView(b.Id, b.Pos.X, b.Pos.Y, f.Key, f.Name, b.Role, b.Size, leader, target, b.External));
            }
        }

        var warfare = war.GetModule("warfare") as Modules.Warfare;
        var plans = warfare == null ? [] : warfare.OpenPlans(war).Where(p => p.Known).Select(p =>
        {
            var t = war.Places[p.Target];
            return new PlanView(war.Places[p.From].Name, t.Name, t.Pos.X, t.Pos.Y, war.Factions[p.Faction].Key, war.Factions[p.Faction].Name,
                t.Owner >= 0 ? war.Factions[t.Owner].Name : "nobody", p.Bands, p.MarchAt - war.Now);
        }).ToList();
        var sieges = new List<SiegeView>(siegeMap.Count);
        foreach (var (placeId, (besiegerId, count)) in siegeMap)
        {
            var p = war.PlaceById(placeId);
            if (p == null) continue;
            var besieger = war.Factions[besiegerId];
            var holder = p.Owner >= 0 && p.Owner < war.Factions.Count ? war.Factions[p.Owner] : null;
            sieges.Add(new SiegeView(
                p.Id, p.Name, p.Pos.X, p.Pos.Y,
                holder?.Key ?? "", holder?.Name ?? "nobody",
                besieger.Key, besieger.Name, count,
                warfare?.SiegeLeft(war, p.Id)?.Holds ?? -1, warfare?.SiegeLeft(war, p.Id)?.Stay ?? -1));
        }

        var flipped = new List<FlippedPlaceView>();
        foreach (var p in war.Places)
        {
            if (!p.Real || p.Owner == p.OrigOwner || p.Owner < 0 || p.Owner >= war.Factions.Count) continue;
            if (siegeMap.ContainsKey(p.Id)) continue; // already shown as an active siege
            var holder = war.Factions[p.Owner];
            string orig = p.OrigOwner >= 0 && p.OrigOwner < war.Factions.Count ? war.Factions[p.OrigOwner].Name : "nobody";
            flipped.Add(new FlippedPlaceView(p.Id, p.Name, p.Pos.X, p.Pos.Y, p.Kind, holder.Key, holder.Name, orig));
        }

        return new DustlifeView
        {
            Hours = war.Now,
            Sieges = sieges,
            Plans = plans,
            Marching = marching,
            Flipped = flipped,
        };
    }
}
