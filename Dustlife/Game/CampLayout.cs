// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace Dustlife.Game;

/// <summary>One piece of a siege camp: the game's BUILDING record, where it stands (world X, Z) and how it is turned.</summary>
public readonly record struct CampPiece(string Record, Vector2 At, Quaternion Rotation);

/// <summary>
/// A siege camp laid out by hand from the game's own pieces (user, 2026-12-28: "we need tents, barrels, wooden fences and walls"): a ring
/// of split-rail fence with its opening toward the besieged town, tents at the back, fires with camp beds round them, barrels and crates,
/// torches at the opening; the big camp (two war bands and more) adds a command tent, a shade cover, a second fire, short makeshift walls
/// beside the opening and two mounted crossbows behind them. Sizes are the pieces' mesh boxes (measured 2026-12-28: a fence is 77 long
/// on its own X, a short wall 44 on its own Z from its origin, a small tent opens toward its own +Z). Pure: the ground comes later.
/// </summary>
public static class CampLayout
{
    public const string Fence = "18912-Newwworld.mod", FenceB = "18916-Newwworld.mod", FenceC = "18917-Newwworld.mod";
    public const string WallShort = "3082-walls.mod";
    public const string SmallTent = "2614-Cannibals.mod", MediumTent = "2330-Cannibals.mod", CommandTent = "18028-small_changes_otto.mod";
    public const string ShadeCover = "5205-TwoStorey.mod";
    public const string Campfire = "16848-nodes_otto1.mod", CampBed = "16845-nodes_otto1.mod", Stool = "3468-otto.mod", TorchPost = "5437-new_furniture_otto.mod";
    public const string Barrel = "5351-furniture_otto.mod", SmallBarrel = "5355-furniture_otto.mod", Crate = "5463-new_furniture_otto.mod";
    public const string Crossbow = "2887-gamedata.base";

    public const float SmallRadius = 150, LargeRadius = 260;
    /// <summary>A fence piece's length, and the step from one to the next along the ring.</summary>
    public const float FenceLength = 77, FenceStep = 80;
    /// <summary>Half the opening toward the town, in degrees.</summary>
    public const float SmallGate = 26, LargeGate = 20;

    /// <summary>
    /// The turn about the up axis that brings a piece's own <paramref name="axis"/> (X, Z) onto <paramref name="toward"/>. Both ways round
    /// are tried and the one that fits is kept, so it holds whichever way the game's turns run.
    /// </summary>
    public static Quaternion Facing(Vector2 axis, Vector2 toward)
    {
        float angle = MathF.Atan2(toward.X, toward.Y) - MathF.Atan2(axis.X, axis.Y);
        var want = Vector3.Normalize(new Vector3(toward.X, 0, toward.Y));
        var from = new Vector3(axis.X, 0, axis.Y);
        var a = Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        var b = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -angle);
        return Vector3.Dot(Vector3.Transform(from, a), want) >= Vector3.Dot(Vector3.Transform(from, b), want) ? a : b;
    }

    public static List<CampPiece> Build(bool large, Vector2 centre, Vector2 town)
    {
        var front = town - centre;
        front = front.LengthSquared() < 1 ? Vector2.UnitY : Vector2.Normalize(front);
        var right = new Vector2(front.Y, -front.X);
        var pieces = new List<CampPiece>();
        Vector2 P(float r, float f) => centre + right * r + front * f;
        void Add(string record, Vector2 at, Vector2 axis, Vector2 toward) => pieces.Add(new CampPiece(record, at, Facing(axis, toward)));
        void Plain(string record, float r, float f) => Add(record, P(r, f), Vector2.UnitY, front);
        void Tent(string record, float r, float f) => Add(record, P(r, f), Vector2.UnitY, Vector2.Normalize(centre - P(r, f)));   // its mouth to the fire

        void Fire(float r, float f, int beds)
        {
            Plain(Campfire, r, f);
            for (int i = 0; i < beds; i++)
            {
                float a = MathF.PI * (0.5f + i / (float)Math.Max(1, beds - 1));            // the half ring away from the opening
                var at = P(r, f) + right * (MathF.Cos(a) * 32) - front * (MathF.Sin(a) * 32);
                Add(CampBed, at, Vector2.UnitX, Vector2.Normalize(P(r, f) - at));           // lying toward the fire
            }

            Plain(Stool, r - 12, f + 16);
            Plain(Stool, r + 12, f + 16);
        }

        void Stores(float r, float f)
        {
            Plain(Barrel, r, f);
            Plain(Barrel, r + 16, f + 4);
            Plain(SmallBarrel, r + 8, f + 15);
            Plain(SmallBarrel, r - 9, f + 12);
            Plain(Crate, r + 22, f - 9);
            Plain(Crate, r + 2, f - 14);
        }

        float radius = large ? LargeRadius : SmallRadius, gate = (large ? LargeGate : SmallGate) * MathF.PI / 180;
        int n = Math.Max(6, (int)(MathF.Tau * radius / FenceStep));
        for (int i = 0; i < n; i++)
        {
            float a = MathF.Tau * i / n;                                                    // 0 is the front
            float off = MathF.Abs(a > MathF.PI ? a - MathF.Tau : a);
            if (off < gate) continue;                                                       // the opening
            var dir = right * MathF.Sin(a) + front * MathF.Cos(a);
            var tangent = new Vector2(dir.Y, -dir.X);
            Add(i % 3 == 0 ? FenceB : i % 3 == 1 ? Fence : FenceC, centre + dir * radius, Vector2.UnitX, tangent);
        }

        float post = radius * MathF.Sin(gate) + 12;
        Plain(TorchPost, post, radius * MathF.Cos(gate));
        Plain(TorchPost, -post, radius * MathF.Cos(gate));

        if (!large)
        {
            Fire(0, 0, 4);
            Tent(SmallTent, 80, -55);
            Tent(SmallTent, -80, -55);
            Tent(MediumTent, 0, -100);
            Stores(55, 35);
            return pieces;
        }

        Fire(0, 0, 4);
        Fire(-120, 70, 4);
        Tent(CommandTent, 0, -135);
        Tent(MediumTent, -160, -60);
        Tent(MediumTent, 165, -70);
        Tent(SmallTent, 130, 90);
        Tent(SmallTent, -60, 160);
        Tent(SmallTent, 190, 20);
        Plain(ShadeCover, 95, -5);
        Stores(70, 60);
        Stores(-70, -40);
        Plain(TorchPost, 0, -40);
        Plain(TorchPost, -150, 20);
        // short makeshift walls outside the fence on both sides of the opening (a wall runs 44 along its own Z from its origin), and a
        // mounted crossbow behind each
        float gy = radius * MathF.Cos(gate) + 30;
        Add(WallShort, P(post + 20, gy), Vector2.UnitY, right);
        Add(WallShort, P(-post - 20, gy), Vector2.UnitY, -right);
        Plain(Crossbow, post + 40, gy - 55);
        Plain(Crossbow, -post - 40, gy - 55);
        return pieces;
    }
}
