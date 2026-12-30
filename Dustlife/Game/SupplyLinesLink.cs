// Dustlife (A-Life for Kenshi) for Meitou: optional reflection link to PZA's Supply Lines (EconomyApi v1). Author: PZA. Licence: GPLv3 or later.
using System.Reflection;
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>
/// Optional reflection bridge to <c>PZA.SupplyLines.Meitou.EconomyApi</c>. Zero hard dependency; never throws.
/// When Supply Lines is loaded and active, Dustlife's <see cref="Economy"/> reads bloc food/arms from Supply Lines'
/// per-place stocks and consumes warband raise costs via <c>EconomyApi.TryConsume</c>.
/// </summary>
public sealed class SupplyLinesLink(Func<Type?>? find = null) : IEconomySource
{
    const long RetryCooldownMs = 10_000;
    readonly Func<Type?> _find = find ?? FindApi;
    readonly bool _throttle = find == null;
    readonly Dictionary<string, string> _nodeIds = new(StringComparer.Ordinal);
    Func<bool>? _active, _enabled;
    Func<string, string, double>? _stock;
    Func<string, string, double, string, bool>? _tryConsume;
    Func<string, double>? _foodDays;
    long _nextTryMs;
    bool _bound;

    public bool Bound => _bound;
    public int Calls, Consumed, Failed;

    static Type? FindApi() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "SupplyLines.Meitou")
        ?.GetType("PZA.SupplyLines.Meitou.EconomyApi");

    bool Bind()
    {
        if (_bound) return true;
        if (_throttle)
        {
            long now = Environment.TickCount64;
            if (now < _nextTryMs) return false;
            _nextTryMs = now + RetryCooldownMs;
        }
        try
        {
            Type? t = _find();
            if (t == null) return false;
            if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 1) return false;
            _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static)?.GetMethod?.CreateDelegate<Func<bool>>();
            _enabled = t.GetProperty("Enabled", BindingFlags.Public | BindingFlags.Static)?.GetMethod?.CreateDelegate<Func<bool>>();   // 0.12.0; older ones only say Active
            _stock = t.GetMethod("Stock", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string)])?.CreateDelegate<Func<string, string, double>>();
            _tryConsume = t.GetMethod("TryConsume", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string), typeof(double), typeof(string)])?.CreateDelegate<Func<string, string, double, string, bool>>();
            _foodDays = t.GetMethod("FoodDays", BindingFlags.Public | BindingFlags.Static, [typeof(string)])?.CreateDelegate<Func<string, double>>();   // EconomyApi 8 (0.16.0); null on older ones
            _bound = _active != null && _stock != null && _tryConsume != null;
            return _bound;
        }
        catch (Exception)
        {
            _active = null;
            _enabled = null;
            _stock = null;
            _tryConsume = null;
            _foodDays = null;
            _bound = false;
            return false;
        }
    }

    string CachedNodeId(string key)
    {
        if (!_nodeIds.TryGetValue(key, out var id))
            _nodeIds[key] = id = NodeId(key);
        return id;
    }

    public bool Active
    {
        get
        {
            if (!Bind()) return false;
            try { return _active!(); }
            catch (Exception) { Failed++; return false; }
        }
    }

    /// <summary>Whether Supply Lines is running in this world (its own switch and <c>supply off</c> included): it then rebuilds ruins itself.</summary>
    public bool Running
    {
        get
        {
            if (!Active) return false;
            if (_enabled == null) return true;
            try { return _enabled(); }
            catch (Exception) { Failed++; return false; }
        }
    }

    /// <summary>
    /// Supply Lines names a place by its node id, <c>town:&lt;placement id&gt;</c>; Dustlife's place key is the bare placement id. Until 0.12.0
    /// the bare key was sent, Supply Lines knew no such place and answered 0 for every stock: with both mods running, every faction's food
    /// and arms read 0, no band could be raised, and the main war stood still (server run of 2026-12-27: 67 bands, all settled, 0 events and
    /// "0 raises paid" in 62 game hours).
    /// </summary>
    public static string NodeId(string key) => key.StartsWith("town:", StringComparison.Ordinal) ? key : "town:" + key;

    /// <summary>Stock answers above zero (a link that only ever reads 0 is a failed link).</summary>
    public long Stocked;

    public double Stock(string node, string good)
    {
        if (!Bind()) return 0;
        try
        {
            Calls++;
            double got = _stock!(CachedNodeId(node), good);
            if (!double.IsFinite(got)) got = 0;
            if (got > 0) Stocked++;
            return got;
        }
        catch (Exception) { Failed++; return 0; }
    }

    /// <summary>Food answers at or above zero (a besieged town whose food Supply Lines knows).</summary>
    public long FoodAnswers;

    public double FoodDays(string node)
    {
        if (!Bind() || _foodDays == null) return -1;
        try
        {
            double got = _foodDays(CachedNodeId(node));
            if (!double.IsFinite(got)) got = -1;
            if (got >= 0) FoodAnswers++;
            return got;
        }
        catch (Exception) { Failed++; return -1; }
    }

    public bool TryConsume(string node, string good, double amount, string reason)
    {
        if (!Bind()) return false;
        try
        {
            Calls++;
            bool ok = _tryConsume!(CachedNodeId(node), good, amount, reason);
            if (ok) Consumed++;
            return ok;
        }
        catch (Exception) { Failed++; return false; }
    }

    public string Summary() =>
        $"PZA's Supply Lines: {(_bound ? "linked" : "not found")}, {Calls} calls, {Stocked} stock answers above zero, {Consumed} raises paid, {FoodAnswers} siege food answers{(_bound && _foodDays == null ? " (this Supply Lines has no FoodDays: sieges run on Dustlife's clock)" : "")}, {Failed} failed"
        + (_bound && Calls > 1000 && Stocked == 0 ? " (WARNING: every stock read 0: the war cannot raise a band)" : "");
}
