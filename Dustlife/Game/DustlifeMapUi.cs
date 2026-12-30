// Dustlife (A-Life for Kenshi) for Meitou: world map markers (Overview Map tab). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using GutenStructure.Localisation;
using Meitou.Game.Ui;

namespace Dustlife.Game;

/// <summary>
/// Shows Dustlife's active sieges, conquered places, and marching warbands on the world map.
/// Reads only the immutable <see cref="DustlifeView"/> the drawn snapshot carries, so a joined player sees the server's war.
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

    public void Register(UiRegistration registration)
    {
        registration.AddMapMarkers(Markers);
        registration.AddDialogueReplies(BlockadeReplies);
    }

    /// <summary>
    /// The two answers to a siege camp's leader who stopped one of the player's people with food (<see cref="Blockade"/>): only in a talk
    /// with that leader, while the challenge is open. The press only notes the answer; the world's step acts on it.
    /// </summary>
    IEnumerable<UiDialogueReply> BlockadeReplies(UiDialogueContext talk)
    {
        if (!settings.Enabled || !settings.Blockade) return [];
        if (!BlockadeTalk.Open.TryGetValue(EngineBlockade.Key(talk.Conversation.Npc), out var stop)) return [];
        int place = stop.Place;
        return
        [
            new UiDialogueReply(ModText.Get("Hand over the food."), () => { BlockadeTalk.Answer(place, true); talk.Leave(); }),
            new UiDialogueReply(ModText.Format("No. This food goes to {1}.", stop.Town), () => { BlockadeTalk.Answer(place, false); talk.Leave(); }),
        ];
    }

    IEnumerable<UiMapMarker> Markers(UiMapContext map)
    {
        if (!settings.Enabled || !settings.MapMarkers) return [];
        var view = DustlifeView.In(map.Snapshot.Extras);
        if (view is null) return [];
        if (!ReferenceEquals(view, _shown)) (_shown, _markers) = (view, Make(view));
        return _markers;
    }

    internal static List<UiMapMarker> Make(DustlifeView view)
    {
        var markers = new List<UiMapMarker>(view.Sieges.Count + view.Flipped.Count + view.Marching.Count);

        foreach (var s in view.Sieges)
        {
            string tip = ModText.Format("{1} (Under Siege)", s.PlaceName)
                + "\n" + ModText.Format("Besieger: {1} ({2})", s.BesiegerName, Bands(s.BesiegerBands))
                + "\n" + ModText.Format("Defender: {1}", s.HolderName);
            if (s.HoldsHours >= 0 && s.StayHours >= 0)
                tip += "\n" + ModText.Format("The town holds out: {1}", About(s.HoldsHours)) + "\n" + ModText.Format("The besiegers can stay: {1}", About(s.StayHours));
            markers.Add(new UiMapMarker(
                new Vector2(s.X, s.Z),
                "Town",
                SiegeColour,
                ModText.Format("{1} [SIEGE]", s.PlaceName),
                tip,
                FromLevel: 0,
                Scale: 1.3f));
        }

        foreach (var p in view.Plans)
            markers.Add(new UiMapMarker(
                new Vector2(p.X, p.Z),
                "Town",
                ColourOf(p.FactionKey),
                ModText.Format("{1} [ATTACK PLANNED]", p.TargetName),
                PlanTip(p),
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
            string tip = ModText.Format("{1} (Captured)", p.PlaceName) + "\n" + ModText.Format("Holder: {1}", p.HolderName)
                + "\n" + ModText.Format("Formerly: {1}", p.OrigHolderName);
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
            string tip = b.Role switch
            {
                BandRole.Invader => ModText.Format("{1} Warband ({2})", b.FactionName, b.Size),
                BandRole.Traveller => ModText.Format("{1} Supply column ({2})", b.FactionName, b.Size),
                _ => ModText.Format("{1} Patrol ({2})", b.FactionName, b.Size),
            };
            if (b.LeaderName.Length > 0) tip += "\n" + ModText.Format("Leader: {1}", b.LeaderName);
            if (b.TargetName.Length > 0) tip += "\n" + ModText.Format("Target: {1}", b.TargetName);
            if (b.Role == BandRole.Traveller) tip += "\n" + ModText.Get("Feeds the siege: destroy it and the besiegers leave sooner");
            if (b.LiveSquad) tip += "\n" + ModText.Get("Active squad near you");

            markers.Add(new UiMapMarker(
                new Vector2(b.X, b.Z),
                "Movement",
                ColourOf(b.FactionKey),
                b.Role switch
                {
                    BandRole.Invader => $"{b.FactionName} ({b.Size})",
                    BandRole.Traveller => ModText.Format("{1} supplies", b.FactionName),
                    _ => null,
                },
                tip,
                FromLevel: 1,
                Scale: 0.75f));
        }

        return markers;
    }

    static string PlanTip(PlanView p)
    {
        string bands = p.Bands == 1 ? ModText.Format("1 band from {1}", p.FromName) : ModText.Format("{1} bands from {2}", p.Bands, p.FromName);
        string marches = p.InHours <= 0 ? ModText.Get("Marches: any hour now") : ModText.Format("Marches: in {1}", About(p.InHours));
        return ModText.Format("{1} (Attack planned)", p.TargetName)
            + "\n" + ModText.Format("Attacker: {1} ({2})", p.FactionName, bands)
            + "\n" + ModText.Format("Defender: {1}", p.HolderName)
            + "\n" + marches
            + "\n" + ModText.Get("From stolen war orders");
    }

    static string Bands(int n) => n == 1 ? ModText.Get("1 band") : ModText.Format("{1} bands", n);

    static string About(double hours)
    {
        if (hours < 24) return ModText.Get("less than a day");
        int days = (int)Math.Round(hours / 24);
        return days == 1 ? ModText.Get("about a day") : ModText.Format("about {1} days", days);
    }

    static Vector4 ColourOf(string factionKey) => factionKey switch
    {
        Lore.UnitedCities => UcColour,
        Lore.HolyNation => HnColour,
        Lore.Shek => ShekColour,
        Lore.SlaveTraders or Lore.TradersGuild => GuildColour,
        _ => OtherColour,
    };
}
