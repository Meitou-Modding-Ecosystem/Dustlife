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
    /// <summary>A beat as proposed, to ask for it again. Seq: the war event's number.</summary>
    sealed record Beat(long Seq, int Place, bool Siege, string Kind, double Intensity, double Earliest, double Latest, double Duration, string Reason);

    /// <summary>At most this many beats waiting (the war proposes a handful a day).</summary>
    public const int MaxWaiting = 64;
    /// <summary>A siege beat's window and duration together: older ones are long over.</summary>
    const double SiegeBeatHours = 60;

    readonly List<(int Place, long Seq)> _shownSieges = [];
    readonly Dictionary<long, (Beat Beat, double At)> _waiting = [];
    MethodInfo? _propose, _proposeAt, _ended;
    PropertyInfo? _active, _cap;
    bool _bound;

    /// <summary>Counters for the daily log.</summary>
    public int Proposed, Go, Wait, No, EndedCount, Capped, Failed, WithPlace, Again;

    /// <summary>Beats waiting for their moment now.</summary>
    public int Waiting => _waiting.Count;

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
        // ComposerApi 2 (0.2.1): ProposeAt, the same with the place before `now`. Without a place the Composer's Chronicle link never fires.
        if (v >= 2) _proposeAt = t.GetMethod("ProposeAt", BindingFlags.Public | BindingFlags.Static, [.. propSig[..12], typeof(string), typeof(double)]);
        _ended = t.GetMethod("Ended", BindingFlags.Public | BindingFlags.Static, endSig);
        _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        _cap = t.GetProperty("Cap", BindingFlags.Public | BindingFlags.Static);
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

            // End the town's siege beats when its last siege breaks or the town falls
            if (e.Type == EventType.Capture || (e.Type == EventType.Rout && e.Key is "siege_end" or "siege_broken" && !w.Besieged(e.Place)))
                EndSieges(w, e);

            var mapped = Map(w, e);
            if (mapped == null) continue;
            if (sent >= MaxPerStep) { Capped++; continue; }

            sent++;
            Proposed++;
            if (_proposeAt != null) WithPlace++;
            var (kind, intensity, dur, win) = mapped.Value;
            Ask(w, new Beat(e.Seq, e.Place, e.Type == EventType.SiegeBegan, kind, intensity, e.Time, e.Time + win, dur, string.IsNullOrEmpty(e.Key) ? kind : e.Key));
        }
    }

    /// <summary>
    /// Asks again for the beats the Composer told to wait, once their hour has come, until each is a go or a no: that is how a beat waits
    /// (ComposerApi.Propose). Call it on every step of the war, news or not. A siege that ended meanwhile is no longer asked for. The list is
    /// not saved: after a load the beats still waiting stay news only.
    /// </summary>
    public void AskAgain(World w)
    {
        if (_waiting.Count == 0 || !Bind()) return;
        try
        {
            if (_active != null && _active.GetValue(null) is bool on && !on) { _waiting.Clear(); return; }
        }
        catch (Exception)
        {
            return;
        }

        foreach (var (seq, (beat, at)) in _waiting.OrderBy(x => x.Key).ToList())
        {
            if (w.Now < at) continue;
            _waiting.Remove(seq);
            Again++;
            Ask(w, beat);
        }
    }

    void Ask(World w, Beat b)
    {
        var place = w.PlaceById(b.Place);
        if (place == null) return;
        var (closeness, ties) = Proximity(place, w.PlayerPos);
        string id = Id(b.Seq), arc = $"war:{place.Key}";
        try
        {
            // the Composer refuses a beat over its setting's biggest (calm: 60)
            double intensity = _cap?.GetValue(null) is double cap && double.IsFinite(cap) ? Math.Min(b.Intensity, cap) : b.Intensity;
            object? answer = _proposeAt != null
                ? _proposeAt.Invoke(null, [Source, id, b.Kind, arc, intensity, false, b.Earliest, b.Latest, b.Duration, closeness, ties, b.Reason, "town:" + place.Key, w.Now])
                : _propose!.Invoke(null, [Source, id, b.Kind, arc, intensity, false, b.Earliest, b.Latest, b.Duration, closeness, ties, b.Reason, w.Now]);
            var res = answer as IReadOnlyDictionary<string, object>;
            switch (res != null && res.TryGetValue("Answer", out var av) ? av as string : null)
            {
                case "go":
                    Go++;
                    if (b.Siege) _shownSieges.Add((b.Place, b.Seq));
                    break;
                case "wait":
                    Wait++;
                    double at = res!.TryGetValue("RetryAt", out var rv) && rv is double r && r > w.Now ? r : w.Now + 1;     // false for NaN too
                    if (_waiting.Count < MaxWaiting) _waiting[b.Seq] = (b, at);
                    break;
                case "no":
                    No++;
                    break;
            }
        }
        catch (Exception)
        {
            Failed++;
        }
    }

    /// <summary>
    /// The town's siege beats are over: those shown and waiting since this link was made, and those of the war's kept events, which are in the
    /// save (a siege shown before a load and broken after it).
    /// </summary>
    void EndSieges(World w, WorldEvent end)
    {
        var over = new SortedSet<long>(_shownSieges.Where(x => x.Place == end.Place).Select(x => x.Seq));
        over.UnionWith(_waiting.Values.Where(x => x.Beat.Siege && x.Beat.Place == end.Place).Select(x => x.Beat.Seq));
        over.UnionWith(w.Events.Where(x => x.Type == EventType.SiegeBegan && x.Place == end.Place && x.Seq < end.Seq && w.Now - x.Time <= SiegeBeatHours).Select(x => x.Seq));
        _shownSieges.RemoveAll(x => x.Place == end.Place);
        foreach (long seq in over)
        {
            _waiting.Remove(seq);
            if (_ended == null) continue;
            try
            {
                if (_ended.Invoke(null, [Source, Id(seq), w.Now]) is true) EndedCount++;
            }
            catch (Exception) { Failed++; }
        }
    }

    static string Id(long seq) => $"dustlife:{seq}";

    public string Summary() =>
        $"PZA's Composer: {(_bound ? "linked" : "not found")}, {Proposed} proposed ({WithPlace} with their place; {Go} go, {Wait} wait, {No} no), {Again} asked again, {Waiting} waiting now, {EndedCount} ended, {Capped} capped, {Failed} failed";
}
