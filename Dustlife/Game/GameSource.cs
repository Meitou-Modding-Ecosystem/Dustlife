// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game.Vendor;
using Dustlife.Modules;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// Reads the game's world for Dustlife (port step 5): the factions and placed towns of <see cref="PopulationData"/>, Logistics Core's
/// edges between them, the towns' current versions, and where the player's people are. Only reads.
/// </summary>
public static class GameSource
{
    /// <summary>
    /// The war built from the game's data with the lore set-up, and the game's relations as Dustlife's.
    /// </summary>
    public static (Core.World War, GameRelations Rel) Build(PopulationData data, DustlifeSettings settings)
    {
        var w = new Core.World();
        w.Cfg.Speed = Lore.GameSpeed;
        w.Cfg.WarlordsSurvive = true;                  // F1: commanders last (director-broker design)
        var factions = Factions(data);
        GameMap.Build(w, factions, Towns(data));
        var edges = VanillaEdges.Build(data).Select(e => (Key(e.From), Key(e.To), e.Cost, e.Kind == EdgeKind.Overland));
        w.Roads = GameMap.Roads(w, edges);
        w.AddModule(new Economy(Lore.Economy(settings.CutRoads)));
        w.AddModule(new Slavery());
        w.AddModule(new Fauna());
        var war = Lore.War(settings.Motives, settings.HubTheatre, settings.WarPlans, settings.SiegeSupply);
        if (settings.ModdedFactions) war.FactionKeys.AddRange(ModdedWarFactions(data, factions).Where(k => !war.FactionKeys.Contains(k)));
        var rules = DustlifeRules.Read();                      // what other mods asked for: by code (DustlifeRules), then by file (RulesFile)
        List<string> notes = RulesFile.ReadAll(ModFiles(data), rules);
        if (rules.Any) notes.Add("rules in effect: " + rules.Text());
        war.FactionKeys.AddRange(rules.MainWar.Order(StringComparer.Ordinal).Where(k => !war.FactionKeys.Contains(k) && factions.Any(f => f.Key == k)));
        SwampState? swamp = null;
        if (settings.SwampTheatre) war.LeaveOut.Add((SwampTheatre.Center, SwampTheatre.Radius));
        MarkRuins(w, data, war.FactionKeys);
        w.AddModule(new Warfare(war));
        if (settings.SwampTheatre)
        {
            SwampTheatre.Apply(w);
            swamp = new SwampState();
            w.AddModule(swamp);
            swamp.Sync(w);
            w.AddModule(new Warfare(SwampTheatre.War(SwampTheatre.Pace)));
        }

        var relations = data.Relations;
        int[] gameIndex = [.. w.Factions.Select(f => relations.IndexOf(f.Key))];
        IReadOnlyList<MinorTheatre> theatres = [.. MinorTheatres.All.Select(t => t.ResolveHomes(w))];
        var raidCfg = RaidRules.Config();
        foreach (var rule in raidCfg.Rules)
            if (rule.Enemies.Contains(Lore.HolyNation))
                foreach (string affiliate in Affiliates(data, Lore.HolyNation))
                    if (!rule.Enemies.Contains(affiliate)) rule.Enemies.Add(affiliate);
        bool fromData = settings.DataFeuds && (settings.MinorWars || settings.Raids);
        if (fromData)
        {
            // who feuds and who raids is read from the loaded records, so an overhaul's factions and towns are found by themselves
            var options = FeudFinder.ForGame(war.FactionKeys);
            // "allow" lifts Dustlife's own hold on a faction; "forbid" wins over "allow" (someone said no)
            options.Skip = [.. options.Skip.Where(k => !rules.Allowed.Contains(k)).Concat(rules.Forbidden).Distinct()];
            // a faction fields fighters when the data gives it a squad that leaves its town, when its squad was picked by hand, or when a mod says so
            var fielders = Fielders(data);
            options.CanField = k => fielders.Contains(k) || MinorTheatres.Patrols.ContainsKey(k) || RaidRules.Squads.ContainsKey(k) || rules.Allowed.Contains(k) || rules.Squads.ContainsKey(k);
            var recorded = NamedEnemies(data, gameIndex);
            bool Named(int a, int b) => recorded(a, b) || (a >= 0 && b >= 0 && a < w.Factions.Count && b < w.Factions.Count && rules.Feud(w.Factions[a].Key, w.Factions[b].Key));
            var plan = FeudFinder.Find(w, Named, options);

            theatres = plan.Theatres;
            notes.AddRange(plan.Notes);
            raidCfg = new RaidsConfig { Name = RaidRules.Name, Rules = plan.Raids };
        }

        if (settings.MinorWars)
            foreach (var t in theatres)
            {
                t.Apply(w);
                w.AddModule(new Warfare(t.War()));
            }

        if (settings.Raids) w.AddModule(new Raids(raidCfg));
        if (settings.FiefdomWar)                               // does nothing until the game's side adds a player's town
        {
            var threats = new TownThreatsConfig();
            // an attack is only ever one the player can see: without real squads and their camps nobody marches
            if (settings.RealSquads && settings.SiegeCamps)
                foreach (var (key, a) in TownAttackers.Find(data, settings.ModdedFactions)) threats.Attackers[key] = (a.People, a.Reach);
            w.AddModule(new TownThreats(threats));
        }
        w.AddModule(new FeudState(settings.MinorWars ? theatres : [], notes, fromData));

        HashSet<int> clans = [.. SwampTheatre.Clans.Select(relations.IndexOf).Where(i => i >= 0)];
        Func<int, int, bool> hostile = Hostility(relations, data.Factions, id => IsModded(data, id), swamp == null ? null : () => swamp.Hot, clans);
        var rel = new GameRelations(gameIndex, hostile, f => relations.PlayerFaction >= 0 && relations.IsHostile(f, relations.PlayerFaction));
        return (w, rel);
    }

    /// <summary>
    /// The game's own relations plus Dustlife's legal-system fallback, for the game's faction numbers. The game's relations are read live
    /// (<see cref="FactionRelations.IsHostile"/>), so deeds, wars, peace and a loaded save reach the war at once; only the structural
    /// fallback (a mod-added legal-system child with no explicit record relation of its own) is worked out once.
    /// </summary>
    internal static Func<int, int, bool> Hostility(FactionRelations relations, IReadOnlyList<FactionData> factions, Func<string, bool> isModded,
        Func<bool>? swampHot, IReadOnlySet<int> clans)
    {
        int factionCount = factions.Count;
        bool[] modded = [.. factions.Select(f => isModded(f.Id))];
        int[] legalParent = [.. factions.Select(f => string.IsNullOrEmpty(f.LegalSystem) || f.LegalSystem == f.Id ? -1 : relations.IndexOf(f.LegalSystem))];
        bool[] explicitRelation = new bool[factionCount * factionCount];
        for (int a = 0; a < factionCount; a++)
        {
            if (a == relations.PlayerFaction) continue;                  // the player's own record table is not used by the game
            foreach (string other in factions[a].Relations.Keys)
            {
                int b = relations.IndexOf(other);
                if (b >= 0 && b < factionCount) explicitRelation[a * factionCount + b] = true;
            }
        }

        return (a, b) =>
        {
            if (a >= 0 && b >= 0 && a < factionCount && b < factionCount && a != b)
            {
                if (relations.IsHostile(a, b)) return true;
                // A mod-added legal-system child (e.g. Rebirth under the Holy Nation) inherits its parent's hostility only when the
                // attacker has no explicit record relation to the child and the game has not changed that relation at run time.
                int parent = legalParent[b];
                if (!explicitRelation[a * factionCount + b] && modded[b] && parent >= 0
                    && relations.Get(a, b) == Math.Min(factions[a].DefaultRelation, factions[b].DefaultRelation)
                    && relations.IsHostile(a, parent)) return true;
            }

            return swampHot != null && a != b && swampHot() && clans.Contains(a) && clans.Contains(b);   // the clans' war is not the game's
        };
    }

    /// <summary>The game's own data files: a faction first defined by any other file comes from a mod.</summary>
    static readonly HashSet<string> VanillaFiles = new(StringComparer.OrdinalIgnoreCase) { "gamedata.base", "Newwworld.mod", "Dialogue.mod", "rebirth.mod" };

    /// <summary>Whether a mod's file defined the faction (not one of the game's four). A record the data does not have is not a mod's.</summary>
    public static bool IsModded(PopulationData data, string factionId) =>
        data.Db.Find(factionId) is { } r && !VanillaFiles.Contains(Path.GetFileName(r.DefinedBy));

    /// <summary>
    /// The mod-added factions that join the war: real people (no animal faction, not a placeholder) holding a placed town/fortress.
    /// A faction with only a farm, outpost, ruin or point of interest stays a regional power, not a main-war belligerent.
    /// </summary>
    public static List<string> ModdedWarFactions(PopulationData data, IReadOnlyList<MapFaction> factions) =>
        ModdedWarFactions(factions, k => IsModded(data, k));

    internal static List<string> ModdedWarFactions(IReadOnlyList<MapFaction> factions, Func<string, bool> isModded) =>
        [.. factions.Where(f => !f.Fauna && !f.NotReal && f.HasBase && isModded(f.Key)).Select(f => f.Key)];

    /// <summary>
    /// Factions that share a legal system with <paramref name="factionKey"/> (e.g. a new Rebirth faction under the Holy Nation).
    /// Used to extend a rule's enemy set without naming the overhaul's new faction.
    /// </summary>
    public static List<string> Affiliates(PopulationData data, string factionKey)
    {
        var holders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in data.Sites)
            if (HolderOf(data, s) is { } holder) holders.Add(holder);
        return Affiliates(data.Factions, id => IsModded(data, id), holders, factionKey);
    }

    internal static List<string> Affiliates(IReadOnlyList<FactionData> factions, Func<string, bool> isModded, IReadOnlySet<string> siteHolders,
        string factionKey)
    {
        var found = new List<string> { factionKey };
        foreach (var fd in factions)
            if (fd.Id != factionKey && !fd.NotReal && isModded(fd.Id) && string.Equals(fd.LegalSystem, factionKey, StringComparison.Ordinal)
                && siteHolders.Contains(fd.Id))
                found.Add(fd.Id);
        return found;
    }

    /// <summary>
    /// A mod-added faction's war squads, picked from its own <c>squads</c> and <c>squad default</c> lists: no traders, no unique squads, no
    /// slave trains, no squads that live in a building or a nest, and only squads the game would spawn for this faction. The roaming military
    /// ones when it has any. The biggest is its invader, the smallest its patrol. A faction whose own lists give none is looked for in
    /// the rest of the data (<see cref="SquadsElsewhere"/>). Null: it has none, and its bands stay off screen.
    /// </summary>
    public static (string Invader, string Patrol)? WarTemplates(PopulationData data, string factionId)
    {
        int fi = data.FactionIndex(factionId);
        if (fi < 0) return null;
        var fd = data.Factions[fi];
        var found = new List<(SquadTemplate T, int Size)>();
        foreach (var id in fd.Squads.Concat(fd.SquadDefault).Select(l => l.Id).Distinct(StringComparer.Ordinal))
        {
            if (data.Db.Find(id) is not { } record || !Meitou.Data.World.ResidentHomes.IsTemplate(record)) continue;
            var t = SquadTemplate.From(record);
            if (t.IsTrader || t.IsUnique || t.Slaves.Count > 0 || t.Prisoners.Count > 0 || t.Building != null || t.Nest.Count > 0) continue;
            if (data.SpawnFactionOf(t) != fi) continue;
            int size = WarSquadSize(t);
            if (size > 0) found.Add((t, size));
        }

        if (found.Count == 0) found = SquadsElsewhere(data, fi);
        if (found.Any(c => c.T.RoamingMilitary)) found.RemoveAll(c => !c.T.RoamingMilitary);
        if (found.Count == 0) return null;
        var bySize = found.OrderBy(c => c.Size).ThenBy(c => c.T.Id, StringComparer.Ordinal).ToList();
        // the biggest is the invader, but not a horde when the faction has a smaller squad too (one squad near the player, not forty people)
        var invader = bySize.LastOrDefault(c => c.Size <= MaxInvaderSize, bySize[0]);
        return (invader.T.Id, bySize[0].T.Id);
    }

    /// <summary>A squad bigger than this is passed over as a faction's invader when it has a smaller one.</summary>
    public const int MaxInvaderSize = 30;

    /// <summary>
    /// For a faction whose own <c>squads</c> lists name no war squad (some mods spawn their factions' squads only through other lists):
    /// every squad record the game would spawn for it, with the same limits and three more, since nothing vouches for these: at least two
    /// people, no shop or caravan goods, and no town's resident, bar guest or default resident. Squads tied to no world state come first;
    /// only when there is none are the gated ones taken.
    /// </summary>
    static List<(SquadTemplate T, int Size)> SquadsElsewhere(PopulationData data, int fi)
    {
        var atHome = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in data.Factions)
            foreach (var l in f.Residents.Concat(f.BarSquads).Concat(f.DefaultResident)) atHome.Add(l.Id);
        foreach (var s in data.Sites)
            foreach (var l in s.Town.Residents) atHome.Add(l.Id);
        var type = data.Factions.SelectMany(f => f.Squads.Concat(f.SquadDefault).Concat(f.Residents)).Select(l => data.Db.Find(l.Id))
            .FirstOrDefault(r => r != null && Meitou.Data.World.ResidentHomes.IsTemplate(r))?.Type;
        List<(SquadTemplate T, int Size)> free = [], gated = [];
        if (type == null) return free;
        foreach (var record in data.Db.OfType(type.Value))
        {
            if (atHome.Contains(record.StringId) || !Meitou.Data.World.ResidentHomes.IsTemplate(record)) continue;
            var t = SquadTemplate.From(record);
            if (t.IsTrader || t.IsUnique || t.Slaves.Count > 0 || t.Prisoners.Count > 0 || t.Building != null || t.Nest.Count > 0 || t.Vendors.Count > 0) continue;
            if (data.SpawnFactionOf(t) != fi) continue;
            int size = WarSquadSize(t);
            if (size >= 2) (t.WorldState.Count == 0 ? free : gated).Add((t, size));
        }

        return free.Count > 0 ? free : gated;
    }

    /// <summary>
    /// Whether Dustlife faction <paramref name="a"/> names <paramref name="b"/> an enemy in the loaded records: an entry of its own
    /// relations at -90 or lower (the records write -100). A faction's default relation does not count, and neither does one the game
    /// marks as not real.
    /// </summary>
    public static Func<int, int, bool> NamedEnemies(PopulationData data, int[] gameIndex) => (a, b) =>
    {
        if (a < 0 || b < 0 || a >= gameIndex.Length || b >= gameIndex.Length) return false;
        int ga = gameIndex[a], gb = gameIndex[b];
        if (ga < 0 || gb < 0 || ga >= data.Factions.Count || gb >= data.Factions.Count) return false;
        var fa = data.Factions[ga];
        return !fa.NotReal && !data.Factions[gb].NotReal && fa.Relations.TryGetValue(data.Factions[gb].Id, out int v) && v <= -90;
    };

    /// <summary>
    /// The mod files of this load order with their paths on disk (for the rules file beside each). Empty when the game's folder or a
    /// file cannot be found: then no rules file is read.
    /// </summary>
    static List<(string Name, string Path)> ModFiles(PopulationData data)
    {
        try
        {
            if (Meitou.Content.GameInstall.Locate() is not { } install) return [];
            var onDisk = Meitou.Data.LoadOrder.FindMods(install);
            return [.. data.Db.Files.Where(onDisk.ContainsKey).Select(f => (f, onDisk[f]))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return []; }
    }

    /// <summary>
    /// The factions that can field fighters away from home, by key: each has, in the loaded data, a squad of its own that is no town's
    /// resident, bar guest or default resident, lives in no building or nest, and holds no trader, unique character, slave or prisoner. A
    /// faction whose every squad lives in its town (Mongrel: residents, guards and bar guests only) hates from behind its walls: it
    /// neither feuds nor raids (user, 2026-12-27: "outcasts that want to lay low").
    /// </summary>
    public static HashSet<string> Fielders(PopulationData data)
    {
        var atHome = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in data.Factions)
            foreach (var l in f.Residents.Concat(f.BarSquads).Concat(f.DefaultResident)) atHome.Add(l.Id);
        foreach (var s in data.Sites)
            foreach (var l in s.Town.Residents) atHome.Add(l.Id);
        var type = data.Factions.SelectMany(f => f.Squads.Concat(f.SquadDefault).Concat(f.Residents)).Select(l => data.Db.Find(l.Id))
            .FirstOrDefault(r => r != null && Meitou.Data.World.ResidentHomes.IsTemplate(r))?.Type;
        var can = new HashSet<string>(StringComparer.Ordinal);
        if (type == null) return can;
        foreach (var record in data.Db.OfType(type.Value))
        {
            if (atHome.Contains(record.StringId) || !Meitou.Data.World.ResidentHomes.IsTemplate(record)) continue;
            var t = SquadTemplate.From(record);
            if (t.IsTrader || t.IsUnique || t.Slaves.Count > 0 || t.Prisoners.Count > 0 || t.Building != null || t.Nest.Count > 0 || WarSquadSize(t) <= 0) continue;
            int fi = data.SpawnFactionOf(t);
            if (fi >= 0 && fi < data.Factions.Count) can.Add(data.Factions[fi].Id);
        }

        return can;
    }

    /// <summary>
    /// Marks the dead ruins (<see cref="Place.Ruin"/>): the places of a faction that holds nothing but ruins and points of interest, sends
    /// no squad anywhere (<see cref="Fielders"/>) and is in no war: the Second Empire's libraries and armouries, the ancient labs. The big
    /// three's own rules already keep them away; a faction a mod adds has none, and a hungry one besieged the nearest Lost Library (a
    /// player's report, 2026-12-29: "is this supposed to be siegeable?"). A ruin where people live and ride out from is not one of them.
    /// </summary>
    static void MarkRuins(Core.World w, PopulationData data, IReadOnlyCollection<string> atWar)
    {
        var fielders = Fielders(data);
        var type = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in data.Sites) type[s.InstanceId] = (int)s.Record.Type;
        // Unowned ruins and points of interest (e.g. Workshop Complexes, Strange Den) are dead ruins too: no faction should claim them.
        foreach (var p in w.Places)
            if (p.OrigOwner < 0 && type.GetValueOrDefault(p.Key) is 4 or 9) p.Ruin = true;
        foreach (var g in w.Places.Where(p => p.OrigOwner >= 0).GroupBy(p => p.OrigOwner))
        {
            string key = w.Factions[g.Key].Key;
            if (atWar.Contains(key) || fielders.Contains(key) || !g.All(p => type.GetValueOrDefault(p.Key) is 4 or 9)) continue;
            foreach (var p in g) p.Ruin = true;
        }
    }

    /// <summary>
    /// Whether a named squad record can stand in for a band: a squad template with people, no unique character, slaves or prisoners.
    /// </summary>
    public static bool UsableSquad(PopulationData data, string id)
    {
        if (data.Db.Find(id) is not { } record || !Meitou.Data.World.ResidentHomes.IsTemplate(record)) return false;
        var t = SquadTemplate.From(record);
        return !t.IsUnique && t.Slaves.Count == 0 && t.Prisoners.Count == 0 && WarSquadSize(t) > 0;
    }

    /// <summary>A squad template's people at most: its listed members (each link's larger count, at least one) and its random ones.</summary>
    public static int WarSquadSize(SquadTemplate t) =>
        (t.Leader != null ? 1 : 0) + t.Squad.Concat(t.Squad2).Sum(l => Math.Max(1, Math.Max(l.V0, l.V1))) + Math.Max(t.NumRandomChars, t.NumRandomCharsMax);

    /// <summary>
    /// Whether the Swamp's order has broken: Shark stands as a version where another clan's boss has moved in (the game's own overrides, which
    /// take when Big Grim is gone), and not the last one, where no boss is left.
    /// </summary>
    public static bool SwampHot(PopulationData data)
    {
        var sites = data.Sites;
        for (int i = 0; i < sites.Count; i++)
        {
            var s = sites[i];
            if (s.Replacement is { } r && SwampHotSite(s.Record.Id, s.Record.Name, r.Name)) return true;
        }
        return false;
    }

    internal static bool SwampHotSite(string? recordId, string? name, string? replacementName) =>
        (recordId == "50321-rebirth.mod" || name == "Shark") && replacementName is { } boss
        && !boss.Contains("all ded", StringComparison.OrdinalIgnoreCase);

    static string Key(string nodeId) => nodeId.StartsWith("town:", StringComparison.Ordinal) ? nodeId[5..] : nodeId;

    static bool IsNest(TownSite s) => s.Record.Type is TownType.Nest or TownType.NestMarker;

    /// <summary>
    /// Who holds a town: its current version's faction; for a nest, which names none in the data, the faction of the squads that live there
    /// (its first resident squad's spawn faction, as the game spawns them: Wildlife when it names none).
    /// </summary>
    public static string? HolderOf(PopulationData data, TownSite s, Dictionary<string, string?>? nestCache = null)
    {
        if (s.Town.Faction is { } f) return f;
        if (!IsNest(s)) return null;
        string townId = s.Town.Id;
        if (nestCache != null && nestCache.TryGetValue(townId, out var cached)) return cached;
        string? found = null;
        foreach (var link in s.Town.Residents)
        {
            if (data.Db.Find(link.Id) is not { } record) continue;
            int fi = data.SpawnFactionOf(SquadTemplate.From(record));
            if (fi >= 0 && fi < data.Factions.Count) { found = data.Factions[fi].Id; break; }
        }

        if (nestCache != null) nestCache[townId] = found;
        return found;
    }

    /// <summary>
    /// The factions that hold a placed town, the player's left out. A faction whose towns are all nests is an animal faction.
    /// </summary>
    public static List<MapFaction> Factions(PopulationData data)
    {
        var sites = new List<(string Holder, bool IsNest, TownType Type)>();
        foreach (var s in data.Sites)
            if (HolderOf(data, s) is { } f && f != FactionData.PlayerId)
                sites.Add((f, IsNest(s), s.Record.Type));
        return Factions(data.Factions, sites);
    }

    internal static List<MapFaction> Factions(IReadOnlyList<FactionData> factions, IReadOnlyList<(string Holder, bool IsNest, TownType Type)> sites)
    {
        var holders = new Dictionary<string, (bool AllNests, int Count, bool HasBase, bool HasSettlement)>();
        foreach (var s in sites)
        {
            if (s.Holder == FactionData.PlayerId) continue;
            bool hasBase = s.Type is TownType.Town or TownType.Military;
            bool hasSettlement = s.Type is TownType.Town or TownType.Military or TownType.Village or TownType.SlaveCamp or TownType.Outpost or TownType.Prison;
            holders[s.Holder] = holders.TryGetValue(s.Holder, out var h)
                ? (h.AllNests && s.IsNest, h.Count + 1, h.HasBase || hasBase, h.HasSettlement || hasSettlement)
                : (s.IsNest, 1, hasBase, hasSettlement);
        }

        var list = new List<MapFaction>();
        foreach (var fd in factions)
        {
            if (!holders.TryGetValue(fd.Id, out var h)) continue;
            list.Add(new MapFaction(fd.Id, fd.Name, h.AllNests, IsSlaver(fd), NotReal: fd.NotReal, HasBase: h.HasBase, HasSettlement: h.HasSettlement, LegalSystem: fd.LegalSystem));
        }

        return list;
    }

    /// <summary>Whether the loaded faction's records make it a slaver (the fundamental type, plus the legacy fallback list).</summary>
    public static bool IsSlaver(FactionData fd) => fd.FundamentalType == FundamentalType.Slaver || Lore.Slavers.Contains(fd.Id);

    /// <summary>The place kind, resource and cap the loaded data gives each placed town, before any theatre sets its seats.</summary>
    internal static Dictionary<string, FeudFinder.PlaceTier> PlaceTiers(PopulationData data)
    {
        var fauna = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var f in Factions(data)) fauna[f.Key] = f.Fauna;
        var tiers = new Dictionary<string, FeudFinder.PlaceTier>(StringComparer.Ordinal);
        foreach (var t in Towns(data))
        {
            bool isFauna = false;
            bool hasOwner = t.Faction != null && fauna.TryGetValue(t.Faction, out isFauna);
            if (GameMap.KindOf(t, hasOwner && isFauna, hasOwner) is { } kr)
                tiers[t.Key] = new FeudFinder.PlaceTier(kr.Kind, kr.Res, Core.World.KindCapOf(kr.Kind));
        }
        return tiers;
    }

    /// <summary>
    /// Re-resolves each minor theatre's protected home keys from the world as it is now (after a save load restored its owners), ranking
    /// places by the loaded data's original kind/resource/cap rather than the kinds a theatre set, and updates its war's doctrines.
    /// </summary>
    internal static void ResolveTheatreHomes(World w, PopulationData data) => ResolveTheatreHomes(w, PlaceTiers(data));

    internal static void ResolveTheatreHomes(World w, IReadOnlyDictionary<string, FeudFinder.PlaceTier> tiers)
    {
        if (FeudState.Of(w) is not { } feuds || feuds.Theatres.Count == 0) return;
        var resolved = new List<MinorTheatre>(feuds.Theatres.Count);
        foreach (var t in feuds.Theatres)
        {
            var next = t.ResolveHomes(w, force: true, tiers);
            resolved.Add(next);
            if (w.GetModule(next.Name) is Modules.Warfare wf) next.ApplyHomeDoctrine(wf.Cfg);
        }
        feuds.ReplaceTheatres(resolved);
    }

    /// <summary>
    /// Every placed town with a placement id, by its base record's kind and its current holder.
    /// </summary>
    public static List<MapTown> Towns(PopulationData data) =>
        [.. data.Sites.Where(s => s.InstanceId.Length > 0)
            .Select(s => new MapTown(s.InstanceId, s.Record.Name, new Vector2(s.Position.X, s.Position.Z), (int)s.Record.Type, HolderOf(data, s), RecordId: s.Record.Id))];

    /// <summary>
    /// What each placed town is now: its override version and its holder.
    /// </summary>
    public static IEnumerable<(string Key, TownVersion Now)> Versions(PopulationData data, Dictionary<string, string?>? nestCache = null) =>
        data.Sites.Where(s => s.InstanceId.Length > 0).Select(s => (s.InstanceId, new TownVersion(s.Replacement?.Id ?? "", HolderOf(data, s, nestCache))));

    /// <summary>
    /// The game's site index of each Dustlife place (by placement id).
    /// </summary>
    public static Dictionary<int, int> SiteOfPlace(PopulationData data, Core.World w)
    {
        var map = new Dictionary<int, int>();
        foreach (var s in data.Sites)
            if (s.InstanceId.Length > 0 && w.FindPlace(s.InstanceId) is >= 0 and var id) map[id] = s.Index;
        return map;
    }

    static readonly ConcurrentDictionary<(Type Type, string Name), Func<object, object?>?> PropGetters = [];

    static Func<object, object?>? BuildPropGetter((Type Type, string Name) key)
    {
        var prop = key.Type.GetProperty(key.Name);
        if (prop?.GetMethod is null || prop.GetIndexParameters().Length != 0) return null;
        var param = Expression.Parameter(typeof(object), "from");
        return Expression.Lambda<Func<object, object?>>(
            Expression.Convert(Expression.Property(Expression.Convert(param, key.Type), prop), typeof(object)), param).Compile();
    }

    static object? ReadCached(object? from, string name)
    {
        if (from is null) return null;
        return PropGetters.GetOrAdd((from.GetType(), name), BuildPropGetter)?.Invoke(from);
    }

    /// <summary>
    /// Every player clan's faction: the one player faction, plus each seat's on a Meitou that keeps a roster of players
    /// (0.27.1 multiplayer: <c>World.Players.Seats[].Faction.Index</c>). Read by name, so the mod still loads on older releases.
    /// </summary>
    public static HashSet<int> PlayerFactions(object world, int player)
    {
        var factions = new HashSet<int>();
        FillPlayerFactions(world, player, factions);
        return factions;
    }

    /// <summary>Populates <paramref name="into"/> with every player clan faction index using cached property getters.</summary>
    public static void FillPlayerFactions(object world, int player, HashSet<int> into)
    {
        into.Clear();
        into.Add(player);
        if (ReadCached(ReadCached(world, "Players"), "Seats") is System.Collections.IEnumerable seats)
            foreach (var seat in seats)
                if (ReadCached(ReadCached(seat, "Faction"), "Index") is int index && index >= 0) into.Add(index);
    }

    /// <summary>True when the squad is autonomous or independent (e.g. Fiefdom town residents, guards, and City Property staff).</summary>
    public static bool IsAutonomousSquad(Meitou.Simulation.World world, int squadId) =>
        squadId >= 0 && world.Squads.Find(squadId) is { } sq && IsAutonomousFlags(sq.Autonomous, sq.Independent);

    internal static bool IsAutonomousFlags(bool autonomous, bool independent) => autonomous || independent;

    /// <summary>
    /// Where the living characters of every player clan stand (X/Z), so bands come near each of them.
    /// Autonomous/independent squads (such as Fiefdom town residents) are skipped so distant settlements do not act as active player rings.
    /// </summary>
    public static IEnumerable<Vector2> PlayerPositions(Meitou.Simulation.World world, IReadOnlySet<int> factions)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { } c || !factions.Contains(c.Faction)) continue;
            if (IsAutonomousSquad(world, c.SquadId)) continue;
            var p = table.Next[s].Position;
            yield return new Vector2(p.X, p.Z);
        }
    }

    /// <summary>
    /// Fills <paramref name="into"/> directly with active player-clan character positions without iterator allocation.
    /// Autonomous/independent squads (such as Fiefdom town residents) are skipped so distant settlements do not act as active player rings.
    /// </summary>
    public static void FillPlayerPositions(Meitou.Simulation.World world, HashSet<int> factions, List<Vector2> into)
    {
        into.Clear();
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { } c || !factions.Contains(c.Faction)) continue;
            if (IsAutonomousSquad(world, c.SquadId)) continue;
            var p = table.Next[s].Position;
            into.Add(new Vector2(p.X, p.Z));
        }
    }
}
