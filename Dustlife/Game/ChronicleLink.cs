// Dustlife for Meitou: optional reflection link to PZA's Chronicle (pza.chronicle). Author: PZA. Licence: GPLv3 or later.
// Pushes off-screen A-Life warbands and named leaders to ChronicleApi v2 without touching Dustlife.Core.World state or RNG.
using System.Reflection;
using Dustlife.Core;

namespace Dustlife.Game;

internal sealed class ChronicleLink(Func<long>? clockMs = null, Func<IEnumerable<Assembly>>? assemblies = null)
{
    /// <summary>While Chronicle is not found, the loaded assemblies are looked through at most this often.</summary>
    public const long RetryMs = 10_000;
    private readonly Func<long> _clock = clockMs ?? (() => Environment.TickCount64);
    private readonly Func<IEnumerable<Assembly>> _assemblies = assemblies ?? (() => AppDomain.CurrentDomain.GetAssemblies());
    private long _nextProbe = long.MinValue;
    /// <summary>How often the loaded assemblies were looked through for Chronicle.</summary>
    public long Probes { get; private set; }
    private Type? _api;
    private PropertyInfo? _active;
    private MethodInfo? _recordSquad;
    private MethodInfo? _recordLeader;
    private bool _probed;
    private double _lastPushHour = -1.0;
    private readonly Dictionary<int, (string Faction, string Role, string Quality, int SizeMax, string Home, string Target, int LeaderId, string LeaderName, string Epithet, double Born, float X, float Z)> _seen = [];

    public bool Bound => _recordSquad != null;
    public long Pushed { get; private set; }

    public void Sync(Core.World war)
    {
        if (!EnsureBound()) return;
        if (war.Now < _lastPushHour + 1.0 && _lastPushHour >= 0) return;
        _lastPushHour = war.Now;

        try
        {
            if (_active?.GetValue(null) is not true) return;

            var aliveNow = new HashSet<int>();
            foreach (var b in war.Bands)
            {
                if (b.Id <= 0) continue;
                aliveNow.Add(b.Id);

                string fac = b.Faction >= 0 && b.Faction < war.Factions.Count ? war.Factions[b.Faction].Key : "";
                string home = b.Home >= 0 && b.Home < war.Places.Count ? war.Places[b.Home].Key : "";
                string target = b.Target >= 0 && b.Target < war.Places.Count ? war.Places[b.Target].Key : "";
                string leaderBio = b.Leader.Id > 0 ? $"dl:{b.Leader.Id}" : "";

                _recordSquad!.Invoke(null, [
                    (long)b.Id, fac, b.Role.ToString(), b.State.ToString(), b.Quality.ToString(),
                    b.Size, b.SizeMax, (double)b.Skill, (double)b.Morale,
                    home, target, leaderBio, b.External,
                    b.Born, war.Now, (double?)null, string.Empty,
                    (double)b.Pos.X, (double)b.Pos.Y
                ]);
                Pushed++;

                if (b.Leader.Id > 0 && !string.IsNullOrWhiteSpace(b.Leader.Name) && _recordLeader != null)
                {
                    _recordLeader.Invoke(null, [
                        (long)b.Leader.Id, (long?)null, b.Leader.Name, b.Leader.Epithet, fac,
                        b.Alive, war.Now, b.Leader.Kills, b.Leader.Battles, b.Leader.Captures, (double)b.Leader.Renown
                    ]);
                }

                _seen[b.Id] = (fac, b.Role.ToString(), b.Quality.ToString(), b.SizeMax, home, target, b.Leader.Id, b.Leader.Name, b.Leader.Epithet, b.Born, b.Pos.X, b.Pos.Y);
            }

            // Record warbands that were removed/wiped since last sync so their history endures in LiteDB.
            List<int>? gone = null;
            foreach (var kv in _seen)
            {
                if (aliveNow.Contains(kv.Key)) continue;
                (gone ??= []).Add(kv.Key);
                var s = kv.Value;
                string leaderBio = s.LeaderId > 0 ? $"dl:{s.LeaderId}" : "";
                _recordSquad!.Invoke(null, [
                    (long)kv.Key, s.Faction, s.Role, "Dead", s.Quality,
                    0, s.SizeMax, 0.0, 0.0,
                    s.Home, s.Target, leaderBio, false,
                    s.Born, war.Now, (double?)war.Now, "wiped_or_disbanded",
                    (double)s.X, (double)s.Z
                ]);
                Pushed++;
            }
            if (gone != null)
            {
                foreach (int id in gone) _seen.Remove(id);
            }
        }
        catch
        {
            // Never throw into Dustlife's tick loop.
        }
    }

    private bool EnsureBound()
    {
        if (_probed && _api != null) return _recordSquad != null;
        // not installed (or not loaded yet): look once, then again every ten seconds at most, not at every call
        long now = _clock();
        if (_probed && now < _nextProbe) return false;
        _probed = true;
        _nextProbe = now + RetryMs;
        Probes++;
        foreach (var asm in _assemblies())
        {
            var t = asm.GetType("PZA.Chronicle.Meitou.ChronicleApi", throwOnError: false);
            if (t == null) continue;
            _api = t;
            _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
            _recordSquad = t.GetMethod("RecordSquad", BindingFlags.Public | BindingFlags.Static);
            _recordLeader = t.GetMethod("RecordLeaderBio", BindingFlags.Public | BindingFlags.Static);
            return _recordSquad != null;
        }
        return false;
    }
}
