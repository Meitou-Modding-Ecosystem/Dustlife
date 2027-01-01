// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Modules;

/// <summary>A faction's economic shape.</summary>
public sealed class EconomyProfile
{
    public string Faction = "";
    /// <summary>Production multipliers (1 = normal).</summary>
    public float FoodMult = 1, ArmsMult = 1;
    /// <summary>Non-empty: this faction's output and upkeep go to that faction's pool (a bloc, e.g. the Slave Traders in the UC's).</summary>
    public string PoolOf = "";
}

/// <summary>The economy's numbers (per game day).</summary>
public sealed class EconomyConfig
{
    /// <summary>Food per day by place kind (territory: times its resource points).</summary>
    public float FoodBase = 3, FoodResource = 2.5f, FoodTerritory = 0.25f;
    public float ArmsBase = 1.0f, ArmsResource = 0.1f;
    /// <summary>Food a man eats per day.</summary>
    public float FoodPerMan = 0.1f;
    /// <summary>Arms to raise one man.</summary>
    public float ArmsPerMan = 0.25f;
    /// <summary>A band is raised only if the pool then still feeds everyone this many days.</summary>
    public float RaiseReserveDays = 4;
    /// <summary>Food stock is capped at this many days of the pool's upkeep (plus 50).</summary>
    public float StockCapDays = 20;
    /// <summary>False = nothing is produced (a falsifier: garrisons must shrink).</summary>
    public bool Production = true;
    /// <summary>With the world's roads: a place its bloc can't reach from one of its bases, by roads its enemies don't block, produces
    /// nothing (a cut road). Off = the reference's economy.</summary>
    public bool CutRoads;
    public List<EconomyProfile> Profiles = [];
}

/// <summary>Optional external per-place economy (PZA's Supply Lines via <c>EconomyApi</c>; design section 6).</summary>
public interface IEconomySource
{
    bool Active { get; }
    double Stock(string node, string good);
    bool TryConsume(string node, string good, double amount, string reason);
    /// <summary>
    /// Days of food left at a place, as Supply Lines counts them (EconomyApi 8: a besieged town cannot forage and eats more); below 0 =
    /// unknown (nobody eats there, the place is asleep, an older Supply Lines). Supply Lines owns this number: never worked out here.
    /// </summary>
    double FoodDays(string node) => -1;
}

/// <summary>
/// Supply for the war, ported from the reference: every place a faction holds produces food and arms each day by its kind (a besieged
/// place produces nothing); a bloc pools its stock; every living band eats; a pool that runs dry loses men to desertion, field bands first
/// and settled garrisons last; Warfare raises a band only when the pool can feed it for a few days and arm it. Deterministic: no
/// randomness. When <see cref="External"/> (PZA's Supply Lines) is active, bloc pools read its per-place stocks and raises draw via TryConsume.
/// </summary>
public sealed class Economy(EconomyConfig cfg) : IModule, ISavedModule
{
    public EconomyConfig Cfg { get; } = cfg;
    /// <summary>Optional Supply Lines takeover source; null or inactive falls back to Dustlife's built-in bloc pools.</summary>
    public IEconomySource? External { get; set; }
    /// <summary>Count of band raises paid from <see cref="External"/>.</summary>
    public long ExternalRaises { get; private set; }
    /// <summary>Raises whose cost Supply Lines' towns could not pay in full, and the arms and food left unpaid in all.</summary>
    public long ExternalShort { get; private set; }
    public double ExternalShortArms { get; private set; }
    public double ExternalShortFood { get; private set; }
    /// <summary>Stock by faction index; a pool holds the stock, its members' entries stay 0.</summary>
    public List<float> Food { get; } = [];
    public List<float> Arms { get; } = [];
    /// <summary>Last tick's daily rates, by pool.</summary>
    public List<float> ProdFood { get; } = [];
    public List<float> ProdArms { get; } = [];
    public List<float> Upkeep { get; } = [];
    public List<long> Deserted { get; } = [];
    public List<long> Raised { get; } = [];
    public List<long> Refused { get; } = [];
    public List<float> HungryHours { get; } = [];
    readonly List<float> _desertAcc = [];
    readonly HashSet<int> _besieged = [];
    bool[] _hasBasePool = [];
    bool[] _hasBaseFaction = [];
    EconomyProfile?[] _profileByFaction = [];
    int _profileSig;
    bool _profileReady;
    int[] _pool = [];
    readonly Dictionary<int, bool[]> _supplied = [];
    readonly Dictionary<int, HashSet<int>> _cutters = [];
    IRelations? _rel;
    double _suppliedHour = double.NaN;
    /// <summary>Place-hours lost to cut roads (a place that would have produced, but its road home was cut).</summary>
    public double CutHours { get; private set; }

    public string Name => "economy";

    public void Save(BinaryWriter w)
    {
        w.Write(Food.Count);
        for (int i = 0; i < Food.Count; i++)
        {
            w.Write(Food[i]);
            w.Write(Arms[i]);
            w.Write(Deserted[i]);
            w.Write(Raised[i]);
            w.Write(Refused[i]);
            w.Write(HungryHours[i]);
            w.Write(_desertAcc[i]);
        }

        w.Write(CutHours);
    }

    public Action Load(BinaryReader r, SaveMap map)
    {
        int n = WorldSave.Count(r);
        var rows = new List<(int F, float Food, float Arms, long D, long Ra, long Re, float H, float Acc)>();
        for (int i = 0; i < n; i++)
            rows.Add((map.Faction(i), Math.Max(0, WorldSave.Fin(r)), Math.Max(0, WorldSave.Fin(r)), r.ReadInt64(), r.ReadInt64(), r.ReadInt64(),
                WorldSave.Fin(r), WorldSave.Fin(r)));
        double cut = WorldSave.FinD(r);
        return () => Apply(rows, cut);
    }

    void Apply(List<(int F, float Food, float Arms, long D, long Ra, long Re, float H, float Acc)> rows, double cut)
    {
        foreach (var row in rows)
        {
            if (row.F < 0) continue;
            while (Food.Count <= row.F)
            {
                Food.Add(0); Arms.Add(0); ProdFood.Add(0); ProdArms.Add(0); Upkeep.Add(0);
                Deserted.Add(0); Raised.Add(0); Refused.Add(0); HungryHours.Add(0); _desertAcc.Add(0);
            }

            (Food[row.F], Arms[row.F], Deserted[row.F], Raised[row.F], Refused[row.F], HungryHours[row.F], _desertAcc[row.F]) =
                (row.Food, row.Arms, row.D, row.Ra, row.Re, row.H, row.Acc);
        }

        CutHours = cut;
        _suppliedHour = double.NaN;
        _pool = [];
    }

    /// <summary>
    /// The economy of a world, or null.
    /// </summary>
    public static Economy? Of(World w) => w.GetModule("economy") as Economy;

    void Sync(World w)
    {
        while (Food.Count < w.Factions.Count)
        {
            Food.Add(0); Arms.Add(0); ProdFood.Add(0); ProdArms.Add(0); Upkeep.Add(0);
            Deserted.Add(0); Raised.Add(0); Refused.Add(0); HungryHours.Add(0); _desertAcc.Add(0);
        }

        int profileSig = ProfileSignature();
        if (!_profileReady || _profileSig != profileSig || _profileByFaction.Length != w.Factions.Count)
        {
            _profileSig = profileSig;
            _profileReady = true;
            _profileByFaction = new EconomyProfile?[w.Factions.Count];
            var byKey = new Dictionary<string, EconomyProfile>(StringComparer.Ordinal);
            foreach (var p in Cfg.Profiles) byKey.TryAdd(p.Faction, p);     // the first entry wins, as Cfg.Profiles.Find did
            for (int i = 0; i < w.Factions.Count; i++) _profileByFaction[i] = byKey.GetValueOrDefault(w.Factions[i].Key);
        }

        if (_pool.Length != w.Factions.Count)
        {
            _pool = new int[w.Factions.Count];
            for (int i = 0; i < _pool.Length; i++)
            {
                _pool[i] = i;
                if (ProfileOf(w, i) is { PoolOf.Length: > 0 } p && w.FindFaction(p.PoolOf) is >= 0 and var to) _pool[i] = to;   // one level only
            }
        }
    }

    int ProfileSignature()
    {
        var h = new HashCode();
        foreach (var p in Cfg.Profiles)
        {
            h.Add(p.Faction, StringComparer.Ordinal);
            h.Add(p.FoodMult);
            h.Add(p.ArmsMult);
            h.Add(p.PoolOf, StringComparer.Ordinal);
        }
        return h.ToHashCode();
    }

    EconomyProfile? ProfileOf(World w, int faction) =>
        faction >= 0 && faction < w.Factions.Count && faction < _profileByFaction.Length ? _profileByFaction[faction] : null;

    /// <summary>
    /// The faction whose pool this faction uses.
    /// </summary>
    public int PoolOf(World w, int faction)
    {
        Sync(w);
        return faction >= 0 && faction < _pool.Length ? _pool[faction] : faction;
    }

    /// <summary>
    /// Whether the pool can arm <paramref name="men"/> and still feed everyone, them included, for the reserve days.
    /// </summary>
    public bool CanRaise(World w, int faction, int men)
    {
        int p = PoolOf(w, faction);
        if (p < 0 || p >= Food.Count || men <= 0) return false;
        float upkeepAfter = Upkeep[p] + men * Cfg.FoodPerMan;
        return Arms[p] >= men * Cfg.ArmsPerMan && Food[p] >= upkeepAfter * Cfg.RaiseReserveDays;
    }

    /// <summary>
    /// Pays for a raised band: its arms and its first day's rations. When <see cref="External"/> is active, draws from Supply Lines' per-place stock.
    /// </summary>
    public void PayRaise(World w, int faction, int men, int homePlace = -1)
    {
        int p = PoolOf(w, faction);
        if (p < 0 || p >= Food.Count || men <= 0) return;
        float armsCost = men * Cfg.ArmsPerMan;
        float foodCost = men * Cfg.FoodPerMan;

        if (External is { Active: true } ext)
        {
            // CanRaise counted the stock of every supplied town of the bloc, so the cost is taken across them too, the band's home first.
            // Before, only the home was asked: when it alone could not pay, nothing was taken and the band was raised for free.
            // a besieged town pays last: since Supply Lines 0.16.0 nothing holds two days of its food back
            var towns = PoolPlaces(w, p).OrderBy(pl => w.Besieged(pl.Id) ? 1 : 0).ThenBy(pl => pl.Id == homePlace ? 0 : 1).ThenBy(pl => pl.Id).ToList();
            float armsLeft = TakeAcross(ext, towns, "arms", armsCost), foodLeft = TakeAcross(ext, towns, "food", foodCost);
            if (armsLeft < armsCost || foodLeft < foodCost) ExternalRaises++;
            if (armsLeft > 0.01f || foodLeft > 0.01f)
            {
                ExternalShort++;                                   // counted: a raise Supply Lines' towns could not pay in full
                ExternalShortArms += armsLeft;
                ExternalShortFood += foodLeft;
            }
        }

        Arms[p] = Math.Max(0, Arms[p] - armsCost);
        Food[p] = Math.Max(0, Food[p] - foodCost);
        Upkeep[p] += foodCost;
        Raised[faction]++;
    }

    /// <summary>Food lost on the road (a besieging army's supply column), from the pool's stores or Supply Lines' stock at its home.</summary>
    public void LoseFood(World w, int faction, float food, int homePlace)
    {
        int p = PoolOf(w, faction);
        if (p < 0 || p >= Food.Count || !(food > 0)) return;
        if (External is { Active: true } ext && (w.PlaceById(homePlace)?.Key is { Length: > 0 } key ? key : FindPoolBaseKey(w, p)) is { } node)
            ext.TryConsume(node, "food", food, "dustlife.column");
        Food[p] = Math.Max(0, Food[p] - food);
    }

    /// <summary>
    /// The places whose Supply Lines stock is a bloc's pool: held by a faction of the pool, not the player's, not locked, not a lair, with a
    /// key, and (with cut roads on) still supplied. The same places the pool's totals are summed over each tick.
    /// </summary>
    IEnumerable<Place> PoolPlaces(World w, int pool)
    {
        foreach (var pl in w.Places)
        {
            if (pl.Owner < 0 || pl.Owner >= w.Factions.Count || pl.PlayerOwned || pl.Locked || pl.Kind == PlaceKind.Lair
                || w.Factions[pl.Owner].Fauna || string.IsNullOrEmpty(pl.Key) || PoolOf(w, pl.Owner) != pool) continue;
            if (Cuts(w) && !Supplied(w, pl.Owner)[pl.Id]) continue;
            yield return pl;
        }
    }

    /// <summary>Takes <paramref name="amount"/> of a good from the towns in order, each giving what it has; returns what could not be taken.</summary>
    static float TakeAcross(IEconomySource ext, List<Place> towns, string good, float amount)
    {
        float left = amount;
        foreach (var pl in towns)
        {
            if (left <= 0.01f) break;
            double has = ext.Stock(pl.Key, good);
            if (!double.IsFinite(has) || has <= 0) continue;
            float take = (float)Math.Min(left, has);
            if (ext.TryConsume(pl.Key, good, take, "dustlife.raise")) left -= take;
        }

        return Math.Max(0, left);
    }

    string? FindPoolBaseKey(World w, int pool)
    {
        foreach (var pl in w.Places)
            if (pl.Owner >= 0 && PoolOf(w, pl.Owner) == pool && pl.Kind == PlaceKind.Base && !string.IsNullOrEmpty(pl.Key))
                return pl.Key;
        return null;
    }

    /// <summary>
    /// A starting store: ten days of output for every pool.
    /// </summary>
    public void OnNewWorld(World w)
    {
        Sync(w);
        Rates(w, 0);
        for (int i = 0; i < Food.Count; i++) { Food[i] = ProdFood[i] * 10; Arms[i] = ProdArms[i] * 10; }
    }

    bool Cuts(World w) => Cfg.CutRoads && w.Roads != null && _rel != null;

    /// <summary>
    /// Which places the pool of <paramref name="faction"/> reaches from its bases by open roads (all true without cut roads), as of this tick.
    /// </summary>
    public bool[] Supplied(World w, int faction)
    {
        Sync(w);
        int pool = PoolOf(w, faction);
        if (!Cuts(w)) { var all = new bool[w.Places.Count]; Array.Fill(all, true); return all; }
        if (!_supplied.TryGetValue(pool, out var ok))
        {
            ok = w.Roads!.Supplied(w, pool, _rel!, f => PoolOf(w, f) == pool);
            _supplied[pool] = ok;
        }

        return ok;
    }

    /// <summary>
    /// The enemy-held or besieged places that cut the pool of <paramref name="faction"/> off from some of its places (empty without cut roads).
    /// </summary>
    public HashSet<int> Cutters(World w, int faction)
    {
        Sync(w);
        int pool = PoolOf(w, faction);
        if (!Cuts(w)) return [];
        if (!_cutters.TryGetValue(pool, out var c))
        {
            c = w.Roads!.Cutters(w, pool, Supplied(w, faction), _rel!, f => PoolOf(w, f) == pool);
            _cutters[pool] = c;
        }

        return c;
    }

    void Rates(World w, float dt)
    {
        int n = w.Factions.Count;
        for (int i = 0; i < n; i++) ProdFood[i] = ProdArms[i] = Upkeep[i] = 0;
        double hour = Math.Floor(w.Now);
        if (hour != _suppliedHour)                                           // supply is worked out once a game hour
        {
            _suppliedHour = hour;
            _supplied.Clear();
            _cutters.Clear();
        }
        if (Cfg.Production)
        {
            _besieged.Clear();
            foreach (var b in w.Bands)
                if (b.Alive && b.State == BandState.Siege && b.Target >= 0) _besieged.Add(b.Target);
            bool checkCuts = Cuts(w);
            if (checkCuts)
            {
                if (_hasBaseFaction.Length != n) { _hasBaseFaction = new bool[n]; _hasBasePool = new bool[n]; }
                Array.Clear(_hasBaseFaction);
                foreach (var pl in w.Places)
                    if (pl.Kind == PlaceKind.Base && pl.Owner >= 0 && pl.Owner < n) _hasBaseFaction[pl.Owner] = true;
                Array.Clear(_hasBasePool);
                for (int fi = 0; fi < n; fi++)
                    if (_hasBaseFaction[fi]) _hasBasePool[PoolOf(w, fi)] = true;
            }
            foreach (var p in w.Places)
            {
                if (p.Owner < 0 || p.Owner >= n || p.PlayerOwned || p.Locked || p.Kind == PlaceKind.Lair || w.Factions[p.Owner].Fauna) continue;
                if (_besieged.Contains(p.Id)) continue;                         // a besieged place produces nothing
                if (checkCuts && _hasBasePool[PoolOf(w, p.Owner)] && !Supplied(w, p.Owner)[p.Id]) { CutHours += dt; continue; }   // its road home is cut: nothing gets through
                (float f, float a) = p.Kind switch
                {
                    PlaceKind.Base => (Cfg.FoodBase, Cfg.ArmsBase),
                    PlaceKind.Resource => (Cfg.FoodResource, Cfg.ArmsResource),
                    _ => (Cfg.FoodTerritory * p.Resource, 0f),
                };
                if (ProfileOf(w, p.Owner) is { } prof) { f *= prof.FoodMult; a *= prof.ArmsMult; }
                int pool = PoolOf(w, p.Owner);
                ProdFood[pool] += f;
                ProdArms[pool] += a;
            }
        }

        foreach (var b in w.Bands)
            if (b.Alive && b.Faction >= 0 && b.Faction < n && !w.Factions[b.Faction].Fauna) Upkeep[PoolOf(w, b.Faction)] += b.Size * Cfg.FoodPerMan;
    }

    public void Tick(World w, float dt, IRelations rel)
    {
        Sync(w);
        _rel = rel;
        Rates(w, dt);
        if (dt <= 0) return;

        // Supply Lines takeover: bloc pools mirror the sum of Supply Lines' per-place stock over each bloc's supplied places.
        if (External is { Active: true } ext)
        {
            for (int p = 0; p < w.Factions.Count; p++)
                if (PoolOf(w, p) == p) { Food[p] = 0; Arms[p] = 0; }
            foreach (var pl in w.Places)
            {
                if (pl.Owner < 0 || pl.Owner >= w.Factions.Count || pl.PlayerOwned || pl.Locked || pl.Kind == PlaceKind.Lair
                    || w.Factions[pl.Owner].Fauna || string.IsNullOrEmpty(pl.Key)) continue;
                if (Cuts(w) && !Supplied(w, pl.Owner)[pl.Id]) continue;
                int pool = PoolOf(w, pl.Owner);
                double f = ext.Stock(pl.Key, "food");
                double a = ext.Stock(pl.Key, "arms");
                if (double.IsFinite(f) && f > 0) Food[pool] += (float)f;
                if (double.IsFinite(a) && a > 0) Arms[pool] += (float)a;
            }
            return;
        }

        float day = dt / 24.0f;
        for (int p = 0; p < w.Factions.Count; p++)
        {
            if (PoolOf(w, p) != p) continue;                                // a member: its pool does the books
            Food[p] += (ProdFood[p] - Upkeep[p]) * day;
            Arms[p] += ProdArms[p] * day;
            Food[p] = Math.Min(Food[p], Upkeep[p] * Cfg.StockCapDays + 50.0f);
            Arms[p] = Math.Min(Arms[p], 500.0f);
            if (!World.Finite(Food[p])) Food[p] = 0;
            if (!World.Finite(Arms[p])) Arms[p] = 0;
            if (Food[p] >= 0) { _desertAcc[p] = 0; continue; }

            // hungry: the unfed men leave (whole men; the rest carries over). Field bands go first, settled garrisons last, largest
            // first within each: a capital is the last place a hungry army abandons.
            HungryHours[p] += dt;
            _desertAcc[p] += -Food[p] / Cfg.FoodPerMan;
            Food[p] = 0;
            int leave = (int)_desertAcc[p];
            _desertAcc[p] -= leave;
            while (leave > 0)
            {
                Band? best = null;
                foreach (var b in w.Bands)
                {
                    if (!b.Alive || b.Faction < 0 || PoolOf(w, b.Faction) != p) continue;
                    if (best == null) { best = b; continue; }
                    bool bField = b.Role != BandRole.Garrison || b.State != BandState.Settled;
                    bool cField = best.Role != BandRole.Garrison || best.State != BandState.Settled;
                    if (bField != cField) { if (bField) best = b; continue; }
                    if (b.Size > best.Size || (b.Size == best.Size && b.Id < best.Id)) best = b;
                }

                if (best == null) break;
                best.Size--;
                leave--;
                Deserted[best.Faction]++;
                if (best.Size <= 0) w.Kill(best);
            }
        }
    }
}
