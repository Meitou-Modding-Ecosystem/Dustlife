// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// <see cref="ICampHost"/> on the game's own camp furniture (<c>World.NestBuildings</c> and the fixture registry: what a bandit camp or a
/// mercenary camp stands up round itself). The pieces and their places are <see cref="CampLayout"/>'s; each is stood on the loaded
/// ground, and one with no ground under it, or on ground much higher or lower than the camp's middle, is left out. Serial phases only. A
/// game without these calls answers below 0 once and is left alone.
/// </summary>
public sealed class EngineCamps(Meitou.Simulation.World world, PopulationData data, IReadOnlyList<int> gameFaction) : ICampHost
{
    /// <summary>A piece whose ground is this far above or below the camp's middle is left out (a cliff, a pit).</summary>
    public const float MaxStep = 70;
    /// <summary>Fewer pieces than this on the ground: the ground is not loaded yet, nothing is put up.</summary>
    public const int MinPieces = 6;

    /// <summary>What went wrong the last time, for the log ("" when nothing did).</summary>
    public string LastError { get; private set; } = "";

    public int Stand(int key, Vector2 at, Vector2 town, int faction, bool large)
    {
        try
        {
            return StandCore(key, at, town, faction, large);
        }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException)
        {
            LastError = e.GetType().Name + ": " + e.Message;
            return -1;
        }
    }

    public void Fold(int key)
    {
        try
        {
            FoldCore(key);
        }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException)
        {
            LastError = e.GetType().Name + ": " + e.Message;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    int StandCore(int key, Vector2 at, Vector2 town, int faction, bool large)
    {
        int owner = faction >= 0 && faction < gameFaction.Count ? gameFaction[faction] : -1;
        if (owner < 0) return 0;
        var walk = world.Walkability;
        float middle = walk.GroundHeight(at.X, at.Y);
        if (!float.IsFinite(middle)) return 0;
        var pieces = new List<NestPiece>();
        foreach (var piece in CampLayout.Build(large, at, town))
        {
            if (data.Db.Find(piece.Record) is null) continue;                 // a load order without that piece
            if (!walk.TryStand(piece.At.X, piece.At.Y, middle, out float y) || MathF.Abs(y - middle) > MaxStep) continue;
            pieces.Add(new NestPiece($"dustlife:camp{key}:{pieces.Count}", piece.Record, new Vector3(piece.At.X, y, piece.At.Y), piece.Rotation));
        }

        if (pieces.Count < MinPieces) return 0;                               // no loaded ground there yet
        FoldCore(key);
        var layout = new NestLayout(pieces, [], []);
        world.NestBuildings.Set(key, layout, owner, at, large ? "dustlife siege camp (large)" : "dustlife siege camp");
        foreach (var piece in pieces) world.Fixtures.RegisterNestBuilding(world, data, piece, owner);
        return pieces.Count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void FoldCore(int key)
    {
        var pieces = world.NestBuildings.Of(key);
        if (pieces.Count > 0) world.Fixtures.UnregisterNestBuildings(world, pieces);
        world.NestBuildings.Remove(key);
    }
}
