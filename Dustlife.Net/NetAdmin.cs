// PZA's admin command from a joined player: taken only from a seat whose verified identity is on the server's pza-admins.txt.
// Author: PZA. Licence: GPLv3 or later.
using Meitou.Content;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;

namespace Dustlife.Net;

static class Admin
{
    public static void Register(ModContext context) =>
        context.RegisterCommand<PzaAdminCommand>("admin", new Codec(), (world, command) => Allow(context, world, command));

    static bool Allow(ModContext context, World world, PzaAdminCommand command)
    {
        if (world.Players.SeatOf(command) is not { } seat) return false;
        if (seat.Id == 0 || PzaAdmin.Listed(DataFolder.Folder("multiplayer", "pza-admins.txt"), seat.PlayerId)) return true;
        context.Log($"admin: refused \"{PzaAdminCommand.Key} {command.Args}\" from {seat.PlayerId ?? $"seat {seat.Id}"} (not on pza-admins.txt)");
        world.Post(command, $"{PzaAdminCommand.Key}: admin command: you are not on this server's PZA admin list");
        return false;
    }

    sealed class Codec : ICommandCodec<PzaAdminCommand>
    {
        public void Write(BinaryWriter writer, PzaAdminCommand command) => writer.Write(command.Args);

        public PzaAdminCommand Read(BinaryReader reader, long tick)
        {
            string args = reader.ReadString();
            return args.Length <= PzaAdminCommand.MaxChars ? new(args) { Tick = tick } : throw new InvalidDataException("admin command too long");
        }
    }
}
