// Dustlife (A-Life for Kenshi) for Meitou: the war's map view as bytes, sent from a server to its players. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Game;

public sealed partial class DustlifeView
{
    const byte WireVersion = 1;

    /// <summary>The most entries of one kind that are sent, and the longest name: a bad packet can't ask for more.</summary>
    internal const int MaxEntries = 1024, MaxName = 200;

    byte[]? _bytes;

    /// <summary>
    /// This view for the wire. A server asks at every publish and a view never changes, so the bytes are made once. Whether a band is a live
    /// squad near somebody stays behind: near whom, the reader can't tell.
    /// </summary>
    public byte[] Bytes()
    {
        if (_bytes is { } made) return made;
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write(WireVersion);
            w.Write(Hours);
            List(w, Sieges, s =>
            {
                w.Write(s.PlaceId); Name(w, s.PlaceName); w.Write(s.X); w.Write(s.Z); Name(w, s.HolderKey); Name(w, s.HolderName);
                Name(w, s.BesiegerKey); Name(w, s.BesiegerName); w.Write(s.BesiegerBands); w.Write(s.HoldsHours); w.Write(s.StayHours);
            });
            List(w, Plans, p =>
            {
                Name(w, p.FromName); Name(w, p.TargetName); w.Write(p.X); w.Write(p.Z); Name(w, p.FactionKey); Name(w, p.FactionName);
                Name(w, p.HolderName); w.Write(p.Bands); w.Write(p.InHours);
            });
            List(w, Marching, b =>
            {
                w.Write(b.Id); w.Write(b.X); w.Write(b.Z); Name(w, b.FactionKey); Name(w, b.FactionName); w.Write((byte)b.Role); w.Write(b.Size);
                Name(w, b.LeaderName); Name(w, b.TargetName);
            });
            List(w, Flipped, p =>
            {
                w.Write(p.PlaceId); Name(w, p.PlaceName); w.Write(p.X); w.Write(p.Z); w.Write((byte)p.Kind); Name(w, p.HolderKey);
                Name(w, p.HolderName); Name(w, p.OrigHolderName);
            });
        }

        return _bytes = stream.ToArray();
    }

    /// <summary>Reads what <see cref="Bytes"/> made; throws <see cref="InvalidDataException"/> or an end of stream on anything else.</summary>
    public static DustlifeView Read(BinaryReader r)
    {
        byte version = r.ReadByte();
        if (version != WireVersion) throw new InvalidDataException($"war map version {version}, expected {WireVersion}");
        return new DustlifeView
        {
            Hours = Real(r),
            Sieges = List(r, () => new SiegeView(r.ReadInt32(), Name(r), Place(r), Place(r), Name(r), Name(r), Name(r), Name(r), r.ReadInt32(), Real(r), Real(r))),
            Plans = List(r, () => new PlanView(Name(r), Name(r), Place(r), Place(r), Name(r), Name(r), Name(r), r.ReadInt32(), Real(r))),
            Marching = List(r, () => new BandView(r.ReadInt32(), Place(r), Place(r), Name(r), Name(r), (BandRole)r.ReadByte(), r.ReadInt32(), Name(r), Name(r), false)),
            Flipped = List(r, () => new FlippedPlaceView(r.ReadInt32(), Name(r), Place(r), Place(r), (PlaceKind)r.ReadByte(), Name(r), Name(r), Name(r))),
        };
    }

    static void List<T>(BinaryWriter w, IReadOnlyList<T> items, Action<T> write)
    {
        int n = Math.Min(items.Count, MaxEntries);
        w.Write((ushort)n);
        for (int i = 0; i < n; i++) write(items[i]);
    }

    static List<T> List<T>(BinaryReader r, Func<T> read)
    {
        int n = r.ReadUInt16();
        if (n > MaxEntries) throw new InvalidDataException($"war map: {n} entries");
        var items = new List<T>(n);
        for (int i = 0; i < n; i++) items.Add(read());
        return items;
    }

    static void Name(BinaryWriter w, string name) => w.Write(name.Length <= MaxName ? name : name[..MaxName]);

    static string Name(BinaryReader r)
    {
        string name = r.ReadString();
        return name.Length <= MaxName ? name : throw new InvalidDataException("war map: name too long");
    }

    static float Place(BinaryReader r) => r.ReadSingle() is var v && float.IsFinite(v) ? v : throw new InvalidDataException("war map: bad position");

    static double Real(BinaryReader r) => r.ReadDouble() is var v && double.IsFinite(v) ? v : throw new InvalidDataException("war map: bad number");
}
