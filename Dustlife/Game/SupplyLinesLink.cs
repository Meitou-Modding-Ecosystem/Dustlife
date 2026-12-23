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
    MethodInfo? _stock, _tryConsume;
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

    public double Stock(string node, string good)
    {
        if (!Bind()) return 0;
        try
        {
            Calls++;
            return _stock!.Invoke(null, [node, good]) is double d && double.IsFinite(d) ? d : 0;
        }
        catch (Exception) { Failed++; return 0; }
    }

    public bool TryConsume(string node, string good, double amount, string reason)
    {
        if (!Bind()) return false;
        try
        {
            Calls++;
            bool ok = _tryConsume!.Invoke(null, [node, good, amount, reason]) is true;
            if (ok) Consumed++;
            return ok;
        }
        catch (Exception) { Failed++; return false; }
    }

    public string Summary() =>
        $"PZA's Supply Lines: {(_bound ? "linked" : "not found")}, {Calls} calls, {Consumed} raises paid, {Failed} failed";
}
