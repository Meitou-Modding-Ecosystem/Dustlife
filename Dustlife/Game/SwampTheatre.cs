// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Modules;

namespace Dustlife.Game;

/// <summary>
/// The Swamp's gang war (setting "Swamp gang war", a test: off by default): a second, small war inside the Swamp's circle, run by the
/// reference's fast rules (<see cref="Lore.ReferenceWar"/>) for the clans only, beside the main war and out of its way.
/// <para>
/// The game's data has the clans at peace and living inside the Swampers' towns, so the theatre brings two things of its own: turf (which
/// clan sits where, from the towns' resident squads: Rot the Hounds, Stone Rat Village the Stone Rats, Grayflayer Village the Grayflayers,
/// Mud Town the Blackshifters), and a wartime hostility between the clans that is not the game's. The two Swamp Villages are open ground
/// nobody's gang holds. Shark is never part of it: who sits there is the game's to decide. The Swamp Ninjas and the Red Sabres are enemies
/// in the game's own relations and fight from their hideouts.
/// </para>
/// </summary>
public static class SwampTheatre
{
    public const string Name = "front.swamp";
    public const string Hounds = "48814-Dialogue.mod", Blackshifters = "48743-Dialogue.mod", Grayflayers = "48791-Dialogue.mod",
        StoneRats = "48753-Dialogue.mod", SwampNinjas = "51638-rebirth.mod", RedSabres = "51652-rebirth.mod", Swampers = "41162-Dialogue.mod";
    /// <summary>The mean of the gang-held places, about 1.2 km from Shark; the circle leaves out the Band of Bones and Squin.</summary>
    public static readonly Vector2 Center = new(-47300, 49300);
    public const float Radius = 25000;

    /// <summary>The reference's timers times this: about one turf change every two days and four fights a day (balance runs, 20 seeds).</summary>
    public const float Pace = 72;

    public static readonly string[] Clans = [Hounds, Blackshifters, Grayflayers, StoneRats];
    public static readonly string[] Fighters = [.. Clans, SwampNinjas, RedSabres];

    /// <summary>Turf by place name: the clan that sits there ("" = open ground).</summary>
    public static readonly (string Place, string Clan)[] Turf =
    [
        ("Rot", Hounds), ("Stone Rat Village", StoneRats), ("Grayflayer Village", Grayflayers), ("Mud Town", Blackshifters),
        ("Swamp Ninja Base", SwampNinjas), ("Red Sabre Hideout", RedSabres), ("Swamp Village", ""),
    ];

    /// <summary>The theatre's war: the reference's rules and timers (times <paramref name="timeScale"/>), the Swamp's circle, the six gangs.</summary>
    public static WarfareConfig War(float timeScale)
    {
        var cfg = Lore.ReferenceWar(timeScale);
        cfg.Name = Name;
        cfg.Scoped = true;
        cfg.Center = Center;
        cfg.Radius = Radius;
        cfg.FactionKeys = [.. Fighters];
        return cfg;
    }

    /// <summary>
    /// Sets the turf on a world not yet started: each turf place inside the circle becomes its clan's base (a gang's seat raises its crews),
    /// open ground becomes nobody's territory. Returns how many places it set; places or clans the map does not have are left alone.
    /// </summary>
    public static int Apply(World w)
    {
        int set = 0;
        var claimed = new HashSet<int>();
        bool SetTurf(Place p, string clan)
        {
            int f = clan.Length == 0 ? -1 : w.FindFaction(clan);
            if (clan.Length > 0 && f < 0) return false;
            p.Owner = p.OrigOwner = f;
            p.Kind = f < 0 ? PlaceKind.Territory : PlaceKind.Base;
            p.Resource = 1;
            p.Cap = f < 0 ? 1 : 2;                              // gang crews, not armies
            claimed.Add(p.Id);
            set++;
            return true;
        }
        var done = new bool[Turf.Length];
        foreach (var p in w.Places)
        {
            if (Vector2.Distance(p.Pos, Center) > Radius || p.Ruin) continue;
            int t = Array.FindIndex(Turf, x => x.Place == p.Name);
            if (t < 0) continue;
            if (SetTurf(p, Turf[t].Clan)) done[t] = true;
        }
        // Overhauls rename the Swamp villages; a named clan seat that is gone resolves to that clan's current home inside the circle.
        for (int t = 0; t < Turf.Length; t++)
        {
            string clan = Turf[t].Clan;
            if (clan.Length == 0 || done[t]) continue;
            int f = w.FindFaction(clan);
            if (f < 0) continue;
            if (FeudFinder.PickHome(w, f, Center, Radius) is not { } home || claimed.Contains(home.Id)) continue;
            SetTurf(home, clan);
        }

        return set;
    }
}

/// <summary>
/// The game's relations with the clans' war laid over them: while <paramref name="hot"/> says the gang war is on, the four clans are each
/// other's enemies. Everything else is the game's own.
/// </summary>
public sealed class SwampRelations(IRelations inner, World w, Func<bool> hot) : IRelations
{
    readonly HashSet<int> _clans = [.. SwampTheatre.Clans.Select(w.FindFaction).Where(f => f >= 0)];

    public bool Hostile(int a, int b) => inner.Hostile(a, b) || (a != b && hot() && _clans.Contains(a) && _clans.Contains(b));

    public bool HostileToPlayer(int faction) => inner.HostileToPlayer(faction);
}

/// <summary>
/// Whether the clans' war is on, kept in the save. The clans are at peace in the game's data, so while it is off the four clans take no part
/// (no crews, no targets); the Swamp Ninjas and the Red Sabres, enemies in the game's own relations, fight either way. The game turns it on:
/// Shark changing to a version where another clan's boss sits in it is Big Grim's fall (<see cref="GameSource.SwampHot"/>).
/// </summary>
public sealed class SwampState : IModule, ISavedModule
{
    public const string ModuleName = "swamp.state";
    public string Name => ModuleName;
    public bool Hot { get; private set; }
    /// <summary>The game hour the war last began (-1: never).</summary>
    public double Since { get; private set; } = -1;
    /// <summary>The save had this module: its turf is the save's. False after a load: the save is from before the theatre, set the turf.</summary>
    public bool Loaded { get; private set; }
    /// <summary>Times the war began and ended (a rule that never fires is a failed test).</summary>
    public long Began { get; private set; }
    public long Ended { get; private set; }

    public static SwampState? Of(World w) => w.GetModule(ModuleName) as SwampState;

    /// <summary>Starts or ends the clans' war; true when that changed something.</summary>
    public bool Set(World w, bool hot)
    {
        bool changed = hot != Hot;
        if (changed)
        {
            Hot = hot;
            if (hot) { Since = w.Now; Began++; } else Ended++;
        }

        Sync(w);
        return changed;
    }

    /// <summary>The clans take part only while the war is on.</summary>
    public void Sync(World w)
    {
        foreach (string clan in SwampTheatre.Clans)
            if (w.FindFaction(clan) is >= 0 and var f) w.Factions[f].Enabled = Hot;
    }

    public void Tick(World world, float dt, IRelations rel) => Sync(world);

    public void Save(BinaryWriter w)
    {
        w.Write(Hot);
        w.Write(Since);
    }

    public Action Load(BinaryReader r, SaveMap map)
    {
        bool hot = r.ReadBoolean();
        double since = WorldSave.FinD(r);
        return () => (Hot, Since, Loaded) = (hot, since, true);
    }
}
