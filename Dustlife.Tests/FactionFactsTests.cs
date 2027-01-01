// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Game;
using Meitou.Data.Gameplay;

namespace Dustlife.Tests;

/// <summary>
/// Data-driven faction facts and eligibility: slavers, modded war factions, legal-system affiliates and live relation lookups, on
/// synthetic faction records (no game install needed).
/// </summary>
public sealed class FactionFactsTests
{
    static FactionData Faction(string id, string name, int defaultRelation = 0, FundamentalType type = FundamentalType.Civilian,
        bool notReal = false, string? legal = null, params (string Id, int Value)[] relations) => new()
    {
        Id = id, Name = name, DefaultRelation = defaultRelation, FundamentalType = type, NotReal = notReal, LegalSystem = legal,
        Relations = relations.ToDictionary(r => r.Id, r => r.Value),
    };

    [Fact]
    public void A_slaver_comes_from_its_fundamental_type_or_the_legacy_fallback()
    {
        Assert.True(GameSource.IsSlaver(Faction("scav-mod", "Scavengers", type: FundamentalType.Slaver)));
        Assert.True(GameSource.IsSlaver(Faction(Lore.SlaveTraders, "Slave Traders")));           // legacy fallback list
        Assert.False(GameSource.IsSlaver(Faction("farmer", "Farmers", type: FundamentalType.Civilian)));
        Assert.False(GameSource.IsSlaver(Faction("hunter", "Slavers of the Road", type: FundamentalType.Military)));
    }

    [Fact]
    public void Only_real_modded_factions_holding_a_base_join_the_main_war()
    {
        MapFaction[] factions =
        [
            new("vanilla", "Vanilla", false, false, HasBase: true, HasSettlement: true),
            new("mod-base", "Mod Base", false, false, HasBase: true, HasSettlement: true),
            new("mod-farm", "Mod Farm", false, false, HasBase: false, HasSettlement: true),
            new("mod-ruin", "Mod Ruin", false, false, HasBase: false, HasSettlement: false),
            new("mod-notreal", "Mod NotReal", false, false, HasBase: true, HasSettlement: true, NotReal: true),
            new("mod-fauna", "Mod Fauna", true, false, HasBase: true, HasSettlement: true),
        ];
        var modded = new HashSet<string> { "mod-base", "mod-farm", "mod-ruin", "mod-notreal", "mod-fauna" };
        Assert.Equal(["mod-base"], GameSource.ModdedWarFactions(factions, modded.Contains));
    }

    [Fact]
    public void Affiliates_are_visible_modded_site_holders_sharing_the_legal_system()
    {
        FactionData[] factions =
        [
            Faction(Lore.HolyNation, "Holy Nation"),
            Faction("rebirth-mod", "Rebirth", legal: Lore.HolyNation),
            Faction("no-site-mod", "No Site", legal: Lore.HolyNation),
            Faction("notreal-mod", "Not Real", legal: Lore.HolyNation, notReal: true),
            Faction("vanilla-legal", "Vanilla Legal", legal: Lore.HolyNation),
            Faction("other-mod", "Other", legal: "elsewhere"),
        ];
        var holders = new HashSet<string> { Lore.HolyNation, "rebirth-mod", "notreal-mod", "vanilla-legal" };
        var affiliates = GameSource.Affiliates(factions, id => id.EndsWith("-mod", StringComparison.Ordinal), holders, Lore.HolyNation);
        Assert.Equal([Lore.HolyNation, "rebirth-mod"], affiliates);
    }

    [Fact]
    public void Hostility_reads_live_relations_and_uses_the_legal_parent_only_for_unrelated_children()
    {
        FactionData[] factions =
        [
            Faction(Lore.HolyNation, "Holy Nation", -10),
            Faction("rebirth-mod", "Rebirth", 0, legal: Lore.HolyNation, relations: [(Lore.HolyNation, 100)]),
            Faction("flotsam-mod", "Flotsam", 0, relations: [(Lore.HolyNation, -100)]),
            Faction("friend-mod", "Friend", 0, relations: [(Lore.HolyNation, -100), ("rebirth-mod", 50)]),
            Faction("a-mod", "A", 0),
            Faction("b-mod", "B", 0),
        ];
        const int hn = 0, rebirth = 1, flotsam = 2, friend = 3, a = 4, b = 5;
        var relations = FactionRelations.Build(factions);
        bool hot = false;
        var hostile = GameSource.Hostility(relations, factions, id => id.EndsWith("-mod", StringComparison.Ordinal), () => hot,
            new HashSet<int> { a, b });

        Assert.True(hostile(flotsam, rebirth));             // Flotsam hates the Holy Nation; Rebirth has no explicit relation to it
        Assert.False(hostile(friend, rebirth));             // Friend names Rebirth itself: its own relation wins
        Assert.False(hostile(hn, rebirth));
        Assert.False(hostile(a, b));

        relations.Set(flotsam, rebirth, 50);                // the game changes the relation at run time (or a save loads it)
        Assert.False(hostile(flotsam, rebirth));
        relations.Set(hn, rebirth, -100);
        Assert.True(hostile(hn, rebirth));                  // a static start-relations cache would stay false

        Assert.False(hostile(a, a));
        hot = true;                                         // the Swamp's gang war is layered live too
        Assert.True(hostile(a, b));
        Assert.False(hostile(a, a));
    }

    [Fact]
    public void Factions_carry_not_real_base_settlement_legal_system_and_slaver_facts()
    {
        FactionData[] factions =
        [
            Faction(Lore.HolyNation, "Holy Nation", type: FundamentalType.LawEnforcement),
            Faction("raiders-mod", "Raiders", notReal: true),
            Faction("farmer", "Farmers", legal: Lore.UnitedCities),
            Faction("scav-mod", "Scavengers", type: FundamentalType.Slaver),
            Faction("beasts", "Beasts", type: FundamentalType.None),
            Faction(FactionData.PlayerId, "Player"),
        ];
        (string Holder, bool IsNest, TownType Type)[] sites =
        [
            (Lore.HolyNation, false, TownType.Town), (Lore.HolyNation, false, TownType.Village),
            ("raiders-mod", false, TownType.Ruins),
            ("farmer", false, TownType.Village),
            ("scav-mod", false, TownType.Military),
            ("beasts", true, TownType.Nest),
            (FactionData.PlayerId, false, TownType.Town),
        ];
        var map = GameSource.Factions(factions, sites);
        Assert.DoesNotContain(map, f => f.Key == FactionData.PlayerId);

        var hn = map.Single(f => f.Key == Lore.HolyNation);
        Assert.True(hn.HasBase && hn.HasSettlement);
        Assert.False(hn.NotReal || hn.Slaver);
        var raiders = map.Single(f => f.Key == "raiders-mod");
        Assert.True(raiders.NotReal);
        Assert.False(raiders.HasBase || raiders.HasSettlement);
        var farmer = map.Single(f => f.Key == "farmer");
        Assert.False(farmer.HasBase);
        Assert.True(farmer.HasSettlement);
        Assert.Equal(Lore.UnitedCities, farmer.LegalSystem);
        var scav = map.Single(f => f.Key == "scav-mod");
        Assert.True(scav.Slaver);
        Assert.True(scav.HasBase && scav.HasSettlement);
        var beasts = map.Single(f => f.Key == "beasts");
        Assert.True(beasts.Fauna);
        Assert.False(beasts.HasBase || beasts.HasSettlement);
    }

    [Fact]
    public void Shark_is_recognized_by_record_id_or_old_name_and_excludes_the_last_version()
    {
        Assert.True(GameSource.SwampHotSite("50321-rebirth.mod", "Renamed Shark", "Another boss"));
        Assert.True(GameSource.SwampHotSite("other-record", "Shark", "Another boss"));
        Assert.False(GameSource.SwampHotSite("50321-rebirth.mod", "Shark", "all ded"));
        Assert.False(GameSource.SwampHotSite("50321-rebirth.mod", "Shark", "All Ded"));
        Assert.False(GameSource.SwampHotSite("50321-rebirth.mod", "Shark", null));
        Assert.False(GameSource.SwampHotSite("other-record", "Other", "Another boss"));
    }
}
