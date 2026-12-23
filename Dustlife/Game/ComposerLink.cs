// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using System.Reflection;
using Dustlife.Core;

namespace Dustlife.Game;

/// <summary>
/// Proposes Dustlife's bigger war events as story beats to PZA's Composer (<c>PZA.Composer.Meitou.ComposerApi</c> in
/// <c>PZAComposer.Meitou</c>) by reflection, so neither mod depends on the other. With the Composer missing, inactive or too old,
/// nothing is sent and nothing throws.
/// </summary>
public sealed class ComposerLink(Func<Type?>? find = null)
{
    public const string Source = "pza.dustlife";
    /// <summary>At most this many beats proposed per world step.</summary>
    public const int MaxPerStep = 6;
    /// <summary>World distance (game units) over which closeness fades from 1 (at the player) to 0 (far away).</summary>
    public const double FarUnits = 20000.0;
    /// <summary>Distance within which a town counts as a direct player tie.</summary>
    public const double NearTieUnits = 5000.0;

    readonly Func<Type?> _find = find ?? FindComposer;
    readonly Dictionary<int, string> _activeSieges = [];
    MethodInfo? _propose, _ended;
    PropertyInfo? _active;
    bool _bound;

    /// <summary>Counters for the daily log.</summary>
    public int Proposed, Go, Wait, No, EndedCount, Capped, Failed;

    /// <summary>Whether ComposerApi v1+ was found (looked up again until bound: assemblies load in any order).</summary>
    public bool Bound => _bound;

    static Type? FindComposer() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "PZAComposer.Meitou")?.GetType("PZA.Composer.Meitou.ComposerApi");

    /// <summary>Looks for the Composer's API (also called by <see cref="LateBind"/> on its own clock, news or not).</summary>
    public bool Bind()
    {
        if (_bound) return true;
        Type? t;
        try { t = _find(); }
        catch (Exception) { return false; }
        if (t == null) return false;
        if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 1) return false;
        Type[] propSig = [
            typeof(string), typeof(string), typeof(string), typeof(string),
            typeof(double), typeof(bool), typeof(double), typeof(double),
            typeof(double), typeof(double), typeof(int), typeof(string), typeof(double)
        ];
        Type[] endSig = [typeof(string), typeof(string), typeof(double)];
        _propose = t.GetMethod("Propose", BindingFlags.Public | BindingFlags.Static, propSig);
        _ended = t.GetMethod("Ended", BindingFlags.Public | BindingFlags.Static, endSig);
        _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        _bound = _propose != null;
        return _bound;
    }

    /// <summary>Maps a Dustlife event to a Composer beat spec (kind, intensity, durationHours, windowHours), or null if not story-worthy.</summary>
    public static (string Kind, double Intensity, double DurationHours, double WindowHours)? Map(World w, WorldEvent e)
    {
        if (w.PlaceById(e.Place) == null) return null;
        return e.Type switch
        {
            EventType.Capture when e.B >= 0 && e.Key.StartsWith("took", StringComparison.Ordinal) =>
                ("war.fall", e.Importance >= 3 ? 80.0 : 65.0, 18.0, 24.0),
            EventType.SiegeBegan =>
                ("war.siege", e.Importance >= 2 ? 65.0 : 50.0, 24.0, 36.0),
            EventType.Rout when e.Key is "siege_end" or "siege_broken" && !w.Besieged(e.Place) =>
                ("war.siege_broken", 55.0, 12.0, 24.0),
            EventType.Invasion when e.Key is "march" or "raid" =>
                ("war." + e.Key, e.Importance >= 3 ? 65.0 : e.Importance == 2 ? 55.0 : 45.0, 12.0, 24.0),
            _ => null,
        };
    }

    static (double Closeness, int Ties) Proximity(Place place, IReadOnlyList<Vector2> players)
    {
        int ties = place.PlayerOwned ? 1 : 0;
        if (players.Count == 0) return (0.0, ties);
        double best = double.MaxValue;
        foreach (var p in players)
        {
            double d = Vector2.Distance(place.Pos, p);
            if (d < best) best = d;
        }
        double closeness = Math.Clamp(1.0 - best / FarUnits, 0.0, 1.0);
        if (best <= NearTieUnits) ties++;
        return (closeness, ties);
    }

    /// <summary>Proposes fresh Dustlife events as beats to the Composer (when bound and active).</summary>
    public void Forward(World w, IReadOnlyList<WorldEvent> events)
    {
        if (events.Count == 0 || !Bind()) return;
        try
        {
            if (_active != null && _active.GetValue(null) is bool on && !on) return;
        }
        catch (Exception)
        {
            return;
        }

        int sent = 0;
        foreach (var e in events)
        {
            var place = w.PlaceById(e.Place);
            if (place == null) continue;

            // End any active siege beat on this town when the siege breaks or the town falls
            if (_ended != null && _activeSieges.TryGetValue(e.Place, out var siegeId)
                && (e.Type == EventType.Capture || (e.Type == EventType.Rout && e.Key is "siege_end" or "siege_broken" && !w.Besieged(e.Place))))
            {
                try
                {
                    if (_ended.Invoke(null, [Source, siegeId, w.Now]) is true) EndedCount++;
                }
                catch (Exception) { Failed++; }
                _activeSieges.Remove(e.Place);
            }

            var mapped = Map(w, e);
            if (mapped == null) continue;
            if (sent >= MaxPerStep) { Capped++; continue; }

            var (kind, intensity, dur, win) = mapped.Value;
            var (closeness, ties) = Proximity(place, w.PlayerPos);
            string id = $"dustlife:{e.Seq}";
            string arc = $"war:{place.Key}";
            string reason = string.IsNullOrEmpty(e.Key) ? kind : e.Key;

            try
            {
                var res = _propose!.Invoke(null, [
                    Source, id, kind, arc, intensity, false,
                    e.Time, e.Time + win, dur, closeness, ties, reason, w.Now
                ]) as IReadOnlyDictionary<string, object>;
                Proposed++;
                sent++;
                string ans = res != null && res.TryGetValue("Answer", out var av) ? av?.ToString() ?? "" : "";
                if (ans == "go") Go++;
                else if (ans == "wait") Wait++;
                else if (ans == "no") No++;
                if (e.Type == EventType.SiegeBegan && ans == "go") _activeSieges[e.Place] = id;
            }
            catch (Exception)
            {
                Failed++;
            }
        }
    }

    public string Summary() =>
        $"PZA's Composer: {(_bound ? "linked" : "not found")}, {Proposed} proposed ({Go} go, {Wait} wait, {No} no), {EndedCount} ended, {Capped} capped, {Failed} failed";
}
