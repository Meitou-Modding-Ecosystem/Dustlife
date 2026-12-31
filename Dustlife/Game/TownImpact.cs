// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>A town building as <see cref="TownImpact"/> sees it (from Meitou's <c>FixtureRegistry</c>, or a fake in tests).</summary>
public readonly record struct BuildingInfo(string Key, bool IsGate, bool IsWall, bool IsShop, bool IsBar, bool Destroyed, float Condition, bool CanRuin);

/// <summary>What the game can do to town buildings for Dustlife (Meitou 0.40.0's <c>FixtureRegistry</c>; a fake in tests).</summary>
public interface ITownImpactHost
{
    /// <summary>Whether the town's site is registered in <c>FixtureRegistry</c> right now (loaded).</summary>
    bool IsRegistered(int site);

    /// <summary>The buildings of <paramref name="site"/> that <c>CanRuin</c> accepts, in deterministic order.</summary>
    IReadOnlyList<BuildingInfo> BuildingsOf(int site);

    /// <summary>Damages a standing building by <paramref name="amount"/> (0..1 of whole) for faction <paramref name="attackerGameFaction"/> (-1 none).</summary>
    bool DamageBuilding(string buildingKey, float amount, int attackerGameFaction);

    /// <summary>Ruins (<paramref name="destroyed"/> true) or stands up (<paramref name="destroyed"/> false) a building at once.</summary>
    bool SetRuined(string buildingKey, bool destroyed);
}

/// <summary>Tuning numbers for <see cref="TownImpact"/> (times in game hours).</summary>
public sealed class TownImpactConfig
{
    /// <summary>Siege wear added per game hour during investment (phase 1).</summary>
    public float InvestmentWearPerHour = 0.03f;
    /// <summary>Siege wear added per game hour while starving or ready to fall (phase 2-3).</summary>
    public float AssaultWearPerHour = 0.07f;
    /// <summary>Extra wear banked when a place is captured or overrun.</summary>
    public float FallWear = 1.5f;
    /// <summary>Buildings queued to ruin when a base falls (other places queue 1).</summary>
    public int BaseFallRuins = 2;
    /// <summary>Buildings queued to ruin when a resource/territory place falls.</summary>
    public int MinorFallRuins = 1;
    /// <summary>Condition removed per <c>DamageBuilding</c> strike (0..1).</summary>
    public float StrikeAmount = 0.35f;
    /// <summary>Minimum banked wear before a strike is delivered.</summary>
    public float MinStrikeWear = 0.25f;
    /// <summary>Cap on banked wear per place so long off-screen sieges don't flatten an entire city in one tick.</summary>
    public float MaxBankedWear = 6.0f;
    /// <summary>Cap on pending ruins queued per place.</summary>
    public int MaxPendingRuins = 6;
    /// <summary>Cap on pending restorations queued per place.</summary>
    public int MaxPendingRestores = 4;
    /// <summary>Dustlife never ruins more than this fraction of a town's ruinable buildings.</summary>
    public float MaxRuinedFraction = 0.65f;
    /// <summary>Continuous peaceful hours held before one repair/restoration step is banked.</summary>
    public double RestoreIntervalHours = 72.0;
    /// <summary>Hours after the last fight before peace restoration begins.</summary>
    public double PeaceQuietHours = 24.0;
}

/// <summary>Per-place persistent war wear and pending building changes, keyed by place key (<c>InstanceId</c>).</summary>
public sealed class PlaceWear
{
    public float SiegeDamage;
    public int PendingRuins;
    public int PendingRestores;
    public double PeaceHours;
    public int LastAttacker = -1;
}

/// <summary>
/// Translates Dustlife's off-screen sieges, town falls and peaceful occupation into real building damage, ruins and restorations through
/// Meitou 0.40.0's <c>FixtureRegistry</c> (<c>DamageBuilding</c>, <c>SetRuined</c>, <c>CanRuin</c>). Changes for unloaded towns are banked
/// deterministically (hashed and saved) and applied the moment the town registers (via <c>ITownLifecycleObserver.TownLoaded</c> or already loaded).
/// Player-owned buildings are never touched (<c>CanRuin</c> refuses them).
/// </summary>
public sealed class TownImpact(TownImpactConfig? cfg = null)
{
    const uint SaveMagic = 0x444C5449; // "DLTI"
    const int SaveVersion = 1;

    readonly SortedDictionary<string, PlaceWear> _wear = new(StringComparer.Ordinal);
    readonly HashSet<int> _loadedSites = [];
    double _lastHours = -1;

    public TownImpactConfig Cfg { get; } = cfg ?? new TownImpactConfig();

    /// <summary>Counters for logs and tests.</summary>
    public long BuildingsDamaged, BuildingsRuined, BuildingsRestored, ExternalDamageSeen, ExternalRuinsSeen;

    public IReadOnlyDictionary<string, PlaceWear> Wear => _wear;
    public IReadOnlySet<int> LoadedSites => _loadedSites;

    public void OnTownLoaded(int site) => _loadedSites.Add(site);
    public void OnTownUnloading(int site) => _loadedSites.Remove(site);
    public void OnExternalDamage() => ExternalDamageSeen++;
    public void OnExternalRuin() => ExternalRuinsSeen++;

    public void Clear()
    {
        _wear.Clear();
        _loadedSites.Clear();
        _lastHours = -1;
    }

    PlaceWear GetOrCreate(string placeKey)
    {
        if (!_wear.TryGetValue(placeKey, out var w)) _wear[placeKey] = w = new PlaceWear();
        return w;
    }

    /// <summary>
    /// Advances war wear and peace restoration from <paramref name="war"/>'s current state and newly emitted events, then applies pending
    /// changes to any registered towns via <paramref name="host"/>. <paramref name="ruinsRebuiltElsewhere"/>: PZA's Supply Lines is running and
    /// rebuilds resource sites and ruins from delivered materials, so Dustlife only repairs towns (<see cref="PlaceKind.Base"/>), which it doesn't.
    /// </summary>
    public void Step(
        Core.World war,
        IReadOnlyList<WorldEvent> freshEvents,
        ITownImpactHost host,
        IReadOnlyDictionary<int, int> siteOfPlace,
        IReadOnlyList<int> gameFaction,
        bool damageEnabled,
        bool restoreEnabled,
        bool ruinsRebuiltElsewhere = false)
    {
        double dt = _lastHours < 0 ? 0 : Math.Max(0, war.Now - _lastHours);
        _lastHours = war.Now;

        if (damageEnabled) RecordEvents(war, freshEvents);
        if (dt > 0) Accumulate(war, dt, damageEnabled, restoreEnabled, ruinsRebuiltElsewhere);
        ApplyToLoaded(war, host, siteOfPlace, gameFaction, damageEnabled, restoreEnabled, ruinsRebuiltElsewhere);
    }

    void RecordEvents(Core.World war, IReadOnlyList<WorldEvent> events)
    {
        foreach (var e in events)
        {
            if (e.Type is not (EventType.Capture or EventType.Lost)) continue;
            // Vanilla override changes (town_changed / town_emptied) already reset or ruin their own buildings in the engine.
            if (e.Key is "town_changed" or "town_emptied") continue;
            if (war.PlaceById(e.Place) is not { } p) continue;

            var wear = GetOrCreate(p.Key);
            int addRuins = p.Kind == PlaceKind.Base ? Cfg.BaseFallRuins : Cfg.MinorFallRuins;
            wear.PendingRuins = Math.Min(Cfg.MaxPendingRuins, wear.PendingRuins + addRuins);
            wear.SiegeDamage = Math.Min(Cfg.MaxBankedWear, wear.SiegeDamage + Cfg.FallWear);
            wear.PeaceHours = 0;
            wear.PendingRestores = 0;
            if (e.A >= 0) wear.LastAttacker = e.A;
        }
    }

    /// <summary>Whether Dustlife repairs <paramref name="p"/> itself in peacetime.</summary>
    static bool Repairs(Place p, bool ruinsRebuiltElsewhere) => !ruinsRebuiltElsewhere || p.Kind == PlaceKind.Base;

    void Accumulate(Core.World war, double dt, bool damageEnabled, bool restoreEnabled, bool ruinsRebuiltElsewhere)
    {
        var warfare = war.GetModule("warfare") as Warfare;
        var besieged = war.BesiegedPlaces();

        foreach (var p in war.Places)
        {
            if (!p.Real || p.PlayerOwned || p.Kind == PlaceKind.Lair) continue;

            if (besieged.Contains(p.Id))
            {
                if (!damageEnabled) continue;
                int phase = warfare != null && p.Id < warfare.Ps.Count ? warfare.Ps[p.Id].Phase : 1;
                float rate = phase >= 2 ? Cfg.AssaultWearPerHour : Cfg.InvestmentWearPerHour;
                var wear = GetOrCreate(p.Key);
                wear.SiegeDamage = Math.Min(Cfg.MaxBankedWear, wear.SiegeDamage + (float)(rate * dt));
                wear.PeaceHours = 0;
                wear.PendingRestores = 0;
                var attacker = war.Bands.FirstOrDefault(b => b.Alive && b.State == BandState.Siege && b.Target == p.Id);
                if (attacker != null) wear.LastAttacker = attacker.Faction;
            }
            else if (restoreEnabled && Repairs(p, ruinsRebuiltElsewhere) && p.Owner >= 0 && p.Owner < war.Factions.Count && !war.Factions[p.Owner].Fauna)
            {
                if (war.Now - p.LastFight < Cfg.PeaceQuietHours) continue;
                // Factions short on food or arms don't have spare capacity to rebuild.
                if (warfare != null)
                {
                    var (foodShort, armsShort) = warfare.Shortage(war, p.Owner);
                    if (foodShort > 0.5f || armsShort > 0.7f) continue;
                }

                var wear = GetOrCreate(p.Key);
                wear.PeaceHours += dt;
                while (wear.PeaceHours >= Cfg.RestoreIntervalHours)
                {
                    wear.PeaceHours -= Cfg.RestoreIntervalHours;
                    if (wear.PendingRuins > 0)
                    {
                        wear.PendingRuins--;
                    }
                    else if (wear.SiegeDamage > 0)
                    {
                        wear.SiegeDamage = Math.Max(0, wear.SiegeDamage - 1.0f);
                    }
                    else if (wear.PendingRestores < Cfg.MaxPendingRestores)
                    {
                        wear.PendingRestores++;
                    }
                }
            }
        }
    }

    void ApplyToLoaded(
        Core.World war,
        ITownImpactHost host,
        IReadOnlyDictionary<int, int> siteOfPlace,
        IReadOnlyList<int> gameFaction,
        bool damageEnabled,
        bool restoreEnabled,
        bool ruinsRebuiltElsewhere)
    {
        if (_wear.Count == 0) return;
        HashSet<int>? besieged = null;
        foreach (var p in war.Places)
        {
            if (!_wear.TryGetValue(p.Key, out var wear)) continue;
            bool needRuins = damageEnabled && wear.PendingRuins > 0;
            bool needDamage = damageEnabled && wear.SiegeDamage >= Cfg.MinStrikeWear;
            bool needRestore = restoreEnabled && Repairs(p, ruinsRebuiltElsewhere) && wear.PendingRuins == 0 && wear.PendingRestores > 0;
            if (!needRuins && !needDamage && !needRestore) continue;
            if (needRestore && !needRuins && !needDamage && (besieged ??= war.BesiegedPlaces()).Contains(p.Id)) continue;
            if (!siteOfPlace.TryGetValue(p.Id, out int site) || !host.IsRegistered(site)) continue;

            var buildings = host.BuildingsOf(site);
            if (buildings.Count == 0) continue;

            int ruinable = 0, ruined = 0;
            foreach (var b in buildings)
            {
                if (!b.CanRuin) continue;
                ruinable++;
                if (b.Destroyed) ruined++;
            }
            if (ruinable == 0) continue;

            int maxRuined = Math.Max(1, (int)MathF.Floor(ruinable * Cfg.MaxRuinedFraction));
            int attackerGame = wear.LastAttacker >= 0 && wear.LastAttacker < gameFaction.Count ? gameFaction[wear.LastAttacker] : -1;

            if (needRuins)
            {
                foreach (var b in OrderForDamage(buildings))
                {
                    if (wear.PendingRuins <= 0 || ruined >= maxRuined) break;
                    if (!b.CanRuin || b.Destroyed) continue;
                    if (host.SetRuined(b.Key, true))
                    {
                        BuildingsRuined++;
                        ruined++;
                        wear.PendingRuins--;
                    }
                }
                if (ruined >= maxRuined) wear.PendingRuins = 0;
            }

            if (needDamage)
            {
                foreach (var b in OrderForDamage(buildings))
                {
                    if (wear.SiegeDamage < Cfg.MinStrikeWear) break;
                    if (!b.CanRuin || b.Destroyed) continue;
                    float strike = MathF.Min(Cfg.StrikeAmount, wear.SiegeDamage);
                    // Don't push past maxRuined via chip damage either.
                    if (ruined >= maxRuined && b.Condition - strike <= 0.05f) continue;
                    if (host.DamageBuilding(b.Key, strike, attackerGame))
                    {
                        BuildingsDamaged++;
                        wear.SiegeDamage = MathF.Max(0, wear.SiegeDamage - strike);
                        if (b.Condition - strike <= 0)
                        {
                            BuildingsRuined++;
                            ruined++;
                        }
                    }
                }
            }

            if (needRestore && wear.PendingRuins == 0 && !(besieged ??= war.BesiegedPlaces()).Contains(p.Id))
            {
                foreach (var b in OrderForRestore(buildings))
                {
                    if (wear.PendingRestores <= 0) break;
                    if (!b.CanRuin || !b.Destroyed) continue;
                    if (host.SetRuined(b.Key, false))
                    {
                        BuildingsRestored++;
                        wear.PendingRestores--;
                    }
                }
                // Nothing ruined left to restore: drop leftover restore tokens.
                if (!buildings.Any(b => b.CanRuin && b.Destroyed)) wear.PendingRestores = 0;
            }
        }
    }

    /// <summary>Deterministic damage order: gates first, then already-damaged buildings, then non-shops, then by key.</summary>
    static IEnumerable<BuildingInfo> OrderForDamage(IReadOnlyList<BuildingInfo> buildings) =>
        buildings.OrderByDescending(b => b.IsGate)
            .ThenBy(b => b.Condition)
            .ThenBy(b => b.IsShop || b.IsBar)
            .ThenBy(b => b.Key, StringComparer.Ordinal);

    /// <summary>Deterministic restore order: gates first, then shops/bars, then by key.</summary>
    static IEnumerable<BuildingInfo> OrderForRestore(IReadOnlyList<BuildingInfo> buildings) =>
        buildings.OrderByDescending(b => b.IsGate)
            .ThenByDescending(b => b.IsShop || b.IsBar)
            .ThenBy(b => b.Key, StringComparer.Ordinal);

    public void Hash(ref Meitou.Simulation.StateHasher hasher)
    {
        hasher.Add(_wear.Count);
        foreach (var (key, w) in _wear)
        {
            hasher.Add(Meitou.Simulation.Rng.StableHash(key));
            hasher.Add(w.SiegeDamage);
            hasher.Add(w.PendingRuins);
            hasher.Add(w.PendingRestores);
            hasher.Add(BitConverter.DoubleToInt64Bits(w.PeaceHours));
            hasher.Add(w.LastAttacker);
        }
    }

    public void Write(Stream stream)
    {
        using var bw = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        bw.Write(SaveMagic);
        bw.Write(SaveVersion);
        bw.Write(_lastHours);
        bw.Write(_wear.Count);
        foreach (var (key, w) in _wear)
        {
            bw.Write(key);
            bw.Write(w.SiegeDamage);
            bw.Write(w.PendingRuins);
            bw.Write(w.PendingRestores);
            bw.Write(w.PeaceHours);
            bw.Write(w.LastAttacker);
        }
    }

    public int Read(Stream stream)
    {
        _wear.Clear();
        _lastHours = -1;
        if (stream.Position >= stream.Length) return 0;

        using var br = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        uint magic = br.ReadUInt32();
        if (magic != SaveMagic) throw new InvalidDataException($"bad town impact header 0x{magic:X8}");
        int version = br.ReadInt32();
        if (version != SaveVersion) throw new InvalidDataException($"unknown town impact version {version}");
        double last = br.ReadDouble();
        if (!double.IsFinite(last)) throw new InvalidDataException("non-finite town impact clock");
        int count = br.ReadInt32();
        if (count < 0 || count > 100000) throw new InvalidDataException($"bad town impact count {count}");
        var entries = new List<(string Key, PlaceWear Wear)>(count);
        for (int i = 0; i < count; i++)
        {
            string key = br.ReadString();
            float dmg = br.ReadSingle();
            int ruins = br.ReadInt32();
            int restores = br.ReadInt32();
            double peace = br.ReadDouble();
            int attacker = br.ReadInt32();
            if (!float.IsFinite(dmg) || dmg < 0 || ruins < 0 || restores < 0 || !double.IsFinite(peace) || peace < 0)
                throw new InvalidDataException($"corrupt town impact entry '{key}'");
            entries.Add((key, new PlaceWear { SiegeDamage = dmg, PendingRuins = ruins, PendingRestores = restores, PeaceHours = peace, LastAttacker = attacker }));
        }

        _lastHours = last;
        foreach (var (k, w) in entries) _wear[k] = w;
        return entries.Count;
    }

    public string Summary() =>
        $"town impact: {BuildingsDamaged} building hits, {BuildingsRuined} ruined, {BuildingsRestored} restored, {_wear.Count} places tracked";
}
