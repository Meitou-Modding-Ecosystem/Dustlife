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
    readonly Func<Type?> _find = find ?? FindApi;
    PropertyInfo? _active, _enabled;
    MethodInfo? _stock, _tryConsume, _foodDays;
    bool _bound;

    public bool Bound => _bound;
    public int Calls, Consumed, Failed;

    static Type? FindApi() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "SupplyLines.Meitou")
        ?.GetType("PZA.SupplyLines.Meitou.EconomyApi");

    bool Bind()
    {
        if (_bound) return true;
        Type? t;
        try { t = _find(); }
        catch (Exception) { return false; }
        if (t == null) return false;
        if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 1) return false;
        _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        _enabled = t.GetProperty("Enabled", BindingFlags.Public | BindingFlags.Static);   // 0.12.0; older ones only say Active
        _stock = t.GetMethod("Stock", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string)]);
        _tryConsume = t.GetMethod("TryConsume", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string), typeof(double), typeof(string)]);
        _foodDays = t.GetMethod("FoodDays", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);   // EconomyApi 8 (0.16.0); null on older ones
        _bound = _active != null && _stock != null && _tryConsume != null;
        return _bound;
    }

    public bool Active
    {
        get
        {
            if (!Bind()) return false;
            try { return _active!.GetValue(null) is true; }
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
            try { return _enabled.GetValue(null) is true; }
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
            double got = _stock!.Invoke(null, [NodeId(node), good]) is double d && double.IsFinite(d) ? d : 0;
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
            double got = _foodDays.Invoke(null, [NodeId(node)]) is double d && double.IsFinite(d) ? d : -1;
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
            bool ok = _tryConsume!.Invoke(null, [NodeId(node), good, amount, reason]) is true;
            if (ok) Consumed++;
            return ok;
        }
        catch (Exception) { Failed++; return false; }
    }

    public string Summary() =>
        $"PZA's Supply Lines: {(_bound ? "linked" : "not found")}, {Calls} calls, {Stocked} stock answers above zero, {Consumed} raises paid, {FoodAnswers} siege food answers{(_bound && _foodDays == null ? " (this Supply Lines has no FoodDays: sieges run on Dustlife's clock)" : "")}, {Failed} failed"
        + (_bound && Calls > 1000 && Stocked == 0 ? " (WARNING: every stock read 0: the war cannot raise a band)" : "");
}
