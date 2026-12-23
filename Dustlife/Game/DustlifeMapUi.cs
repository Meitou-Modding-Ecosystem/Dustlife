// Dustlife (A-Life for Kenshi) for Meitou: world map markers (Overview Map tab). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Meitou.Game.Ui;

namespace Dustlife.Game;

/// <summary>
/// Shows Dustlife's active sieges, conquered places, and marching warbands on the world map.
/// Reads only the immutable <see cref="DustlifeView"/> snapshot cached per war step.
/// </summary>
sealed class DustlifeMapUi(string id, DustlifeSettings settings) : IUiExtension
{
    static readonly Vector4 UcColour = new(0.28f, 0.58f, 0.92f, 0.92f);
    static readonly Vector4 HnColour = new(0.95f, 0.80f, 0.34f, 0.92f);
    static readonly Vector4 ShekColour = new(0.86f, 0.42f, 0.28f, 0.92f);
    static readonly Vector4 GuildColour = new(0.76f, 0.64f, 0.42f, 0.90f);
    static readonly Vector4 OtherColour = new(0.72f, 0.72f, 0.70f, 0.88f);
    static readonly Vector4 SiegeColour = new(0.95f, 0.18f, 0.14f, 1.0f);

    DustlifeView? _shown;
    List<UiMapMarker> _markers = [];

    public string Id => id;

    public void Register(UiRegistration registration) => registration.AddMapMarkers(Markers);

    IEnumerable<UiMapMarker> Markers(UiMapContext map)
    {
        if (!settings.Enabled || !settings.MapMarkers) return [];
        var view = DustlifeView.Current;
        if (view is null) return [];
        if (!ReferenceEquals(view, _shown)) (_shown, _markers) = (view, Make(view));
        return _markers;
    }

    internal static List<UiMapMarker> Make(DustlifeView view)
    {
        var markers = new List<UiMapMarker>(view.Sieges.Count + view.Flipped.Count + view.Marching.Count);

        foreach (var s in view.Sieges)
        {
            string tip = $"{s.PlaceName} (Under Siege)\nBesieger: {s.BesiegerName} ({s.BesiegerBands} {(s.BesiegerBands == 1 ? "band" : "bands")})\nDefender: {s.HolderName}";
            if (s.HoldsHours >= 0 && s.StayHours >= 0) tip += $"\nThe town holds out: {About(s.HoldsHours)}\nThe besiegers can stay: {About(s.StayHours)}";
            markers.Add(new UiMapMarker(
                new Vector2(s.X, s.Z),
                "Town",
                SiegeColour,
                $"{s.PlaceName} [SIEGE]",
                tip,
                FromLevel: 0,
                Scale: 1.3f));
        }

        foreach (var p in view.Plans)
            markers.Add(new UiMapMarker(
                new Vector2(p.X, p.Z),
                "Town",
                ColourOf(p.FactionKey),
                $"{p.TargetName} [ATTACK PLANNED]",
                $"{p.TargetName} (Attack planned)\nAttacker: {p.FactionName} ({p.Bands} {(p.Bands == 1 ? "band" : "bands")} from {p.FromName})\nDefender: {p.HolderName}\nMarches: {(p.InHours <= 0 ? "any hour now" : "in " + About(p.InHours))}\nFrom stolen war orders",
                FromLevel: 0,
                Scale: 1.2f));

        foreach (var p in view.Flipped)
        {
            string group = p.Kind switch
            {
                PlaceKind.Base => "Town",
                PlaceKind.Resource => "Outpost",
                _ => "Ruin",
            };
            string tip = $"{p.PlaceName} (Captured)\nHolder: {p.HolderName}\nFormerly: {p.OrigHolderName}";
            markers.Add(new UiMapMarker(
                new Vector2(p.X, p.Z),
                group,
                ColourOf(p.HolderKey),
                $"{p.PlaceName} ({p.HolderName})",
                tip,
                FromLevel: 0,
                Scale: 1.0f));
        }

        foreach (var b in view.Marching)
        {
            string role = b.Role switch { BandRole.Invader => "Warband", BandRole.Traveller => "Supply column", _ => "Patrol" };
            string tip = $"{b.FactionName} {role} ({b.Size})";
            if (b.LeaderName.Length > 0) tip += $"\nLeader: {b.LeaderName}";
            if (b.TargetName.Length > 0) tip += $"\nTarget: {b.TargetName}";
            if (b.Role == BandRole.Traveller) tip += "\nFeeds the siege: destroy it and the besiegers leave sooner";
            if (b.LiveSquad) tip += "\nActive squad near you";

            markers.Add(new UiMapMarker(
                new Vector2(b.X, b.Z),
                "Movement",
                ColourOf(b.FactionKey),
                b.Role switch { BandRole.Invader => $"{b.FactionName} ({b.Size})", BandRole.Traveller => $"{b.FactionName} supplies", _ => null },
                tip,
                FromLevel: 1,
                Scale: 0.75f));
        }

        return markers;
    }

    static string About(double hours) => hours < 24 ? "less than a day" : (int)Math.Round(hours / 24) is 1 ? "about a day" : $"about {(int)Math.Round(hours / 24)} days";

    static Vector4 ColourOf(string factionKey) => factionKey switch
    {
        Lore.UnitedCities => UcColour,
        Lore.HolyNation => HnColour,
        Lore.Shek => ShekColour,
        Lore.SlaveTraders or Lore.TradersGuild => GuildColour,
        _ => OtherColour,
    };
}
