// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Collections;
using System.Numerics;
using System.Reflection;

namespace Dustlife.Game;

/// <summary>A player's Fiefdom town on one of their outposts, as Fiefdom reports it.</summary>
public sealed record FiefTown(string Key, int Number, string Name, Vector2 Centre, float Radius);

/// <summary>
/// The optional link to the mod Fiefdom (a player's outposts as living towns), by reflection on <c>Fiefdom.FiefdomApi</c>: no compile-time
/// dependency, and without Fiefdom, or with one that lacks a call, nothing is read and the war never reaches a player's outpost. Reads the
/// towns (<c>GetTowns</c>), their guards (<c>GetTownResidents</c>) and the boxes that count as town stock (<c>GetTownStock</c>: boxes the
/// player keeps for themself are not in that list, so they are never touched); writes a line to a town's own news (<c>PostTownNews</c>,
/// a command) and takes a share out of the stock boxes. Serial phases only.
/// </summary>
public sealed class FiefdomLink
{
    MethodInfo? _towns, _stock, _residents;
    Type? _news;
    bool _probed;

    public bool Bound { get; private set; }
    /// <summary>Why the last read failed ("" when none did); the link is off for this world then.</summary>
    public string Failed { get; private set; } = "";
    public long NewsPosted, UnitsTaken;

    public bool Bind()
    {
        if (_probed) return Bound;
        _probed = true;
        try
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => string.Equals(a.GetName().Name, "Fiefdom", StringComparison.Ordinal));
            var api = asm?.GetType("Fiefdom.FiefdomApi");
            var world = typeof(Meitou.Simulation.World);
            _towns = api?.GetMethod("GetTowns", BindingFlags.Public | BindingFlags.Static, [world]);
            _stock = api?.GetMethod("GetTownStock", BindingFlags.Public | BindingFlags.Static, [world, typeof(string)]);
            _residents = api?.GetMethod("GetTownResidents", BindingFlags.Public | BindingFlags.Static, [world, typeof(string)]);
            _news = asm?.GetType("Fiefdom.PostTownNews");
            Bound = _towns != null && _stock != null && _residents != null;
        }
        catch (Exception)
        {
            Bound = false;
        }

        return Bound;
    }

    /// <summary>Asks again in the next world (a world may load before Fiefdom has bound itself to it).</summary>
    public void Reset()
    {
        _probed = false;
        Bound = false;
        Failed = "";
    }

    /// <summary>The towns on the player's outposts. City properties (Fiefdom lists them under numbers below 1) stand inside a town the war
    /// already has, and are left out.</summary>
    public IReadOnlyList<FiefTown> Towns(Meitou.Simulation.World world)
    {
        var list = new List<FiefTown>();
        if (!Bound) return list;
        try
        {
            foreach (object? t in (IEnumerable)_towns!.Invoke(null, [world])!)
            {
                if (t == null || Get<int>(t, "Number") is not (> 0 and var number) || Get<string>(t, "Key") is not { Length: > 0 } key) continue;
                var centre = Get<Vector2>(t, "Centre");
                if (!float.IsFinite(centre.X) || !float.IsFinite(centre.Y)) continue;
                list.Add(new FiefTown(key, number, Get<string>(t, "Name") is { Length: > 0 } name ? name : key, centre, Math.Max(200, Get<float>(t, "Radius"))));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fail(e);
            list.Clear();
        }

        return list;
    }

    /// <summary>The town's guards, and the units lying in its stock boxes that are loaded now.</summary>
    public (int Guards, int Stock) Count(Meitou.Simulation.World world, string key)
    {
        if (!Bound) return (0, 0);
        try
        {
            int guards = 0, stock = 0;
            foreach (object? r in (IEnumerable)_residents!.Invoke(null, [world, key])!)
                if (r != null && (Get<bool>(r, "IsGuard") || Get<bool>(r, "IsCaptain"))) guards++;
            foreach (var box in Boxes(world, key)) stock += box.Items.Sum(i => Math.Max(0, i.Quantity));
            return (guards, stock);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fail(e);
            return (0, 0);
        }
    }

    /// <summary>
    /// The town's people who are no defenders, by lasting id: every resident Fiefdom lists that is neither a guard nor the guard captain
    /// (shopkeepers, farmers, the steward). Fiefdom makes all of a town's squads in the owner's faction, so without this list a town of
    /// forty residents would count forty defenders. Empty when nothing can be read.
    /// </summary>
    public HashSet<ulong> Civilians(Meitou.Simulation.World world, string key)
    {
        var set = new HashSet<ulong>();
        if (!Bound) return set;
        try
        {
            foreach (object? r in (IEnumerable)_residents!.Invoke(null, [world, key])!)
                if (r != null && !Get<bool>(r, "IsGuard") && !Get<bool>(r, "IsCaptain") && Get<ulong>(r, "LastingId") is > 0 and var id) set.Add(id);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fail(e);
            set.Clear();
        }

        return set;
    }

    /// <summary>A line in the town's own news, as Fiefdom's lines are; false when this Fiefdom has no such command.</summary>
    public bool PostNews(Meitou.Simulation.World world, string key, string text)
    {
        if (!Bound || _news == null) return false;
        try
        {
            if (Activator.CreateInstance(_news, key, text) is not Meitou.Simulation.SimCommand command) return false;
            world.Commands.Enqueue(command);
            NewsPosted++;
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fail(e);
            return false;
        }
    }

    /// <summary>
    /// The attackers carry off <paramref name="share"/> of every stack in the town's stock boxes (whole units, rounded down: a stack of a
    /// few is left alone). Only boxes Fiefdom lists as town stock and the game has loaded; returns the units taken.
    /// </summary>
    public int CarryOff(Meitou.Simulation.World world, string key, float share)
    {
        if (!Bound || !(share > 0)) return 0;
        try
        {
            int taken = 0;
            foreach (var box in Boxes(world, key))
            {
                foreach (var item in box.Items.ToList())
                {
                    int take = (int)(item.Quantity * Math.Min(share, 0.5f));
                    if (take <= 0) continue;
                    item.Quantity -= take;
                    taken += take;
                }
            }

            UnitsTaken += taken;
            return taken;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Fail(e);
            return 0;
        }
    }

    IEnumerable<Meitou.Simulation.Items.Inventory> Boxes(Meitou.Simulation.World world, string key)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (object? id in (IEnumerable)_stock!.Invoke(null, [world, key])!)
            if (id is string site && seen.Add(site) && world.Machines.Find(site)?.Storage is { } box) yield return box;
    }

    void Fail(Exception e)
    {
        Failed = (e is TargetInvocationException { InnerException: { } inner } ? inner : e).Message;
        Bound = false;
    }

    /// <summary>A property of one of Fiefdom's records; the type's default when this version doesn't have it.</summary>
    static T? Get<T>(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o) is T v ? v : default;

    public string Report() => Bound
        ? FormattableString.Invariant($"Fiefdom: linked, {NewsPosted} lines in town news, {UnitsTaken} units of stores carried off")
        : Failed.Length > 0 ? $"Fiefdom: link off ({Failed})" : "Fiefdom: not found";
}
