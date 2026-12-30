// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Globalization;
using System.Text.Json;
using Dustlife.Modules;

namespace Dustlife.Core;

/// <summary>
/// Writes the war as data, one JSON object per line, for a map film of a long run (test command <c>dustlife record</c>): a "map" line
/// first (places, factions, roads), an "ev" line for every event as it happens, a "pos" line every two game hours (the bands on the move
/// and who holds each place), and a "day" line once a game day (who holds each place
/// and with how many bands and men, every band's position, the sieges, each faction's stores and war state). Every line is flushed when it
/// is written, so a crash loses at most the step in hand. A recorder started on a file that already has lines writes its map line again;
/// a reader keeps the last line of each day. It only reads the world.
/// </summary>
public sealed class Recorder(TextWriter output)
{
    long _seq = -1;
    int _day = int.MinValue;
    double _nextPos = double.MinValue;

    /// <summary>A "pos" line this often (game hours): where every band is, for smooth arrows between the day lines.</summary>
    public double PosEveryHours = 2;
    bool _map;

    public long Lines { get; private set; }
    public int LastDay => _day == int.MinValue ? -1 : _day;

    static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    static double R(double v) => double.IsFinite(v) ? Math.Round(v, 2) : 0;

    void Line(object o)
    {
        output.WriteLine(JsonSerializer.Serialize(o, Json));
        output.Flush();
        Lines++;
    }

    /// <summary>Call after every step of the world: the map once, new events, and the day's snapshot when the day turns.</summary>
    public void Step(World w, object? extra = null)
    {
        if (!_map)
        {
            _map = true;
            _seq = w.Events.Count == 0 ? 0 : w.Events[^1].Seq;          // only what happens from here on
            Line(new
            {
                t = "map", hour = R(w.Now), version = 1,
                factions = w.Factions.Select((f, i) => new { i, key = f.Key, name = f.Name, fauna = f.Fauna }),
                places = w.Places.Select(p => new { id = p.Id, key = p.Key, name = p.Name, x = R(p.Pos.X), z = R(p.Pos.Y), kind = p.Kind.ToString(), real = p.Real, orig = p.OrigOwner }),
                roads = w.Roads?.All.Select(e => new[] { e.A, e.B }) ?? [],
                modules = w.Modules.Select(m => m.Name),
            });
        }

        foreach (var e in w.Events)
        {
            if (e.Seq <= _seq) continue;
            _seq = e.Seq;
            Line(new
            {
                t = "ev", seq = e.Seq, hour = R(e.Time), type = e.Type.ToString(), key = e.Key, a = e.A, b = e.B, place = e.Place,
                x = R(e.Pos.X), z = R(e.Pos.Y), imp = e.Importance, text = w.Say(e),
            });
        }

        if (w.Now >= _nextPos)
        {
            _nextPos = w.Now + PosEveryHours;
            // [band, faction, x, z, state (M moving, S settled, G siege, R retreat), target place]
            Line(new
            {
                t = "pos", hour = R(w.Now),
                b = w.Bands.Where(b => b.Alive && !w.Factions[b.Faction].Fauna && b.State != BandState.Settled)
                    .Select(b => new object[] { b.Id, b.Faction, Math.Round(b.Pos.X), Math.Round(b.Pos.Y), b.State switch { BandState.Moving => "M", BandState.Siege => "G", BandState.Retreat => "R", _ => "S" }, b.Target }),
                o = w.Places.Select(p => p.Owner),
            });
        }

        int day = (int)Math.Floor(w.Now / 24.0);
        if (day == _day) return;
        _day = day;
        var econ = Economy.Of(w);
        var wars = w.Modules.OfType<Warfare>().ToList();
        var main = wars.Find(m => m.Name == "warfare");
        var garrison = new Dictionary<int, (int Bands, int Men)>();
        foreach (var b in w.Bands)
        {
            if (!b.Alive || b.State != BandState.Settled || b.Target < 0 || w.PlaceById(b.Target) is not { } at || at.Owner != b.Faction || !w.Settled(b, at.Id)) continue;
            var g = garrison.GetValueOrDefault(at.Id);
            garrison[at.Id] = (g.Bands + 1, g.Men + b.Size);
        }

        Line(new
        {
            t = "day", day, hour = R(w.Now),
            // [place, owner, garrison bands, garrison men, siege phase of the main war (0 none, 1 invested, 2 starving, 3 ready to fall)]
            places = w.Places.Select(p => new[] { p.Id, p.Owner, garrison.GetValueOrDefault(p.Id).Bands, garrison.GetValueOrDefault(p.Id).Men, main != null && p.Id < main.Ps.Count ? main.Ps[p.Id].Phase : 0 }),
            // [band, faction, x, z, state, role, men, target place, module, a real squad in the game]
            bands = w.Bands.Where(b => b.Alive && !w.Factions[b.Faction].Fauna).Select(b => new object[] { b.Id, b.Faction, Math.Round(b.Pos.X), Math.Round(b.Pos.Y), b.State.ToString(), b.Role.ToString(), b.Size, b.Target, b.Owner, b.External ? 1 : 0 }),
            // [place, besieging faction, bands]
            sieges = w.Bands.Where(b => b.Alive && b.State == BandState.Siege && b.Target >= 0).GroupBy(b => (b.Target, b.Faction)).Select(g => new[] { g.Key.Target, g.Key.Faction, g.Count() }),
            // [faction, places, bands, bands lost, places taken, food, arms, war phase of the main war, weariness]
            factions = w.Factions.Select((f, i) => new object[]
            {
                i, w.Places.Count(p => p.Owner == i), w.Bands.Count(b => b.Alive && b.Faction == i), f.Lost, f.Captures,
                econ != null && i < econ.Food.Count ? R(econ.Food[i]) : 0, econ != null && i < econ.Arms.Count ? R(econ.Arms[i]) : 0,
                main != null && i < main.Fs.Count ? main.Fs[i].Phase.ToString() : "", main != null && i < main.Fs.Count ? R(main.Fs[i].Weariness) : 0,
            }).Where(r => (int)r[1] > 0 || (int)r[2] > 0),
            wars = wars.Select(m => new { name = m.Name, captures = m.Fired.Captures, sieges = m.Fired.Sieges, overrun = m.Fired.Overrun }),
            raids = Raids.Of(w) is { } rd ? new { sent = rd.Sent, fights = rd.Fights, arrived = rd.Arrived, won = rd.Sacked, left = rd.Left, freed = rd.Freed } : null,
            extra,
        });
    }

    public static string DayText(int day) => day.ToString(CultureInfo.InvariantCulture);
}
