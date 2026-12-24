// Dustlife (A-Life for Kenshi) for Meitou: the multiplayer part. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Game;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;

namespace Dustlife.Net;

public static class Hook
{
    public static void Register(ModContext context)
    {
        context.RegisterSnapshotExtra<DustlifeView>("map", new MapCodec());
        context.AddSystem("map", _ => new MapSource(), SystemAnchor.End);
        DustlifeView.InSnapshots();
        Admin.Register(context);
        context.Log("multiplayer: the server sends the war's World Map markers to its players; admins on pza-admins.txt can run the dustlife commands");
    }

    sealed class MapSource : ISnapshotSource
    {
        public object? Publish(World world) => DustlifeView.Current;
    }

    sealed class MapCodec : ISnapshotExtraCodec<DustlifeView>
    {
        public void Write(BinaryWriter writer, DustlifeView extra) => writer.Write(extra.Bytes());
        public DustlifeView Read(BinaryReader reader) => DustlifeView.Read(reader);
    }
}
