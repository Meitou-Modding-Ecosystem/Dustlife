// PZA's admin console command, the same for every PZA Meitou mod. Author: PZA.
// Licence: GPLv3 or later. One console command per mod; help and status answer where they are typed, everything else is sent as a
// command the world runs (single player or the server). Newer Meitou members are read by name, so the mod loads on older releases.
using System.Linq.Expressions;
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;

namespace Dustlife;

/// <summary>An admin subcommand on its way to the world: the text after the command's name.</summary>
public sealed record PzaAdminCommand(string Args) : SimCommand
{
    /// <summary>This mod's console command.</summary>
    public const string Key = "dustlife";
    public const int MaxChars = 200;
}

/// <summary>The mod's on / off switch for one world, saved with it. One instance per mod; each new world turns it on again, then a
/// save that has it off says so.</summary>
public sealed class PzaSwitch : ITickSystem, IModSaveData
{
    public bool Off { get; set; }

    public void Write(Stream stream) => stream.Write([1, Off ? (byte)1 : (byte)0]);

    public void Read(Stream stream) => Off = stream.ReadByte() == 1 && stream.ReadByte() == 1;
}

/// <summary>What the console gave: the words after the command's name, the command tick, the command queue and the shown
/// snapshot's mod extras (a joined player's only view of the server's state).</summary>
public sealed record ConsoleCall(IReadOnlyList<string> Arguments, long Tick, Action<SimCommand> Enqueue, IReadOnlyList<object> Extras);

public static class PzaAdmin
{
    static object? Read(object? from, string name) => from?.GetType().GetProperty(name)?.GetValue(from);

    /// <summary>Adds the console command; false on a Meitou without console commands for mods (before 0.25.0).</summary>
    public static bool AddConsole(ModContext context, string usage, string help, Func<ConsoleCall, string> run)
    {
        var add = context.GetType().GetMethod("AddConsoleCommand");
        if (add == null) return false;
        var type = add.GetParameters()[3].ParameterType;                    // Func<ConsoleCommandContext, string>
        var given = Expression.Parameter(type.GetGenericArguments()[0]);
        Func<object, string> handler = raw => run(new ConsoleCall(
            (IReadOnlyList<string>)Read(raw, "Arguments")!, (long)Read(raw, "Tick")!, (Action<SimCommand>)Read(raw, "Enqueue")!,
            Read(Read(raw, "Snapshot"), "Extras") as IReadOnlyList<object> ?? []));
        var body = Expression.Invoke(Expression.Constant(handler), Expression.Convert(given, typeof(object)));
        add.Invoke(context, [PzaAdminCommand.Key, usage, help, Expression.Lambda(type, body, given).Compile()]);
        return true;
    }

    /// <summary>The console side: help and status answer here, a known admin subcommand is sent to the world.</summary>
    public static string Console(ConsoleCall call, IReadOnlyCollection<string> admin, string help, Func<string> status)
    {
        string sub = call.Arguments.Count == 0 ? "help" : call.Arguments[0].ToLowerInvariant();
        if (sub == "help") return help;
        if (sub == "status") return status();
        if (!admin.Contains(sub)) return $"{PzaAdminCommand.Key}: no subcommand '{sub}' ({PzaAdminCommand.Key} help lists them)";
        string args = string.Join(' ', call.Arguments);
        if (args.Length > PzaAdminCommand.MaxChars) return $"{PzaAdminCommand.Key}: too long";
        call.Enqueue(new PzaAdminCommand(args) { Tick = call.Tick });
        return $"{PzaAdminCommand.Key} {sub}: sent; the answer arrives in your messages (in multiplayer: admins on the server's list only)";
    }

    /// <summary>The world side: runs one admin command, logs it and answers its sender. <paramref name="run"/> gets the words.</summary>
    public static void Handle(World world, PzaAdminCommand command, Action<string> log, Func<string[], string> run)
    {
        string result;
        try { result = run(command.Args.Split(' ', StringSplitOptions.RemoveEmptyEntries)); }
        catch (Exception e) when (e is not OutOfMemoryException) { result = $"failed: {e.Message}"; }
        log($"admin: {Who(world, command)} ran \"{PzaAdminCommand.Key} {command.Args}\" -> {result}");
        Reply(world, command, $"{PzaAdminCommand.Key} {command.Args}: {result}");
    }

    public static string Who(World world, SimCommand command)
    {
        var roster = Read(world, "Players");
        var seat = roster?.GetType().GetMethod("SeatOf")?.Invoke(roster, [command]);
        if (Read(seat, "Id") is int id && id != 0) return Read(seat, "PlayerId") as string ?? $"seat {id}";
        return Read(Read(world, "Settings"), "Server") is null ? "single player" : "server";
    }

    /// <summary>To the sender's messages (0.27.1); on an older release, to the game's message line.</summary>
    public static void Reply(World world, SimCommand command, string message)
    {
        if (world.GetType().GetMethod("Post", [typeof(SimCommand), typeof(string)]) is { } post) post.Invoke(world, [command, message]);
        else world.Post(message);
    }

    /// <summary>Whether <paramref name="identity"/> is a line of the admin list (text after # ignored). Read each time, so edits count at
    /// once; a missing or unreadable file means no remote admins.</summary>
    public static bool Listed(string path, string? identity)
    {
        if (string.IsNullOrEmpty(identity)) return false;
        try
        {
            return File.ReadLines(path).Any(line => line.Split('#')[0].Trim().Equals(identity, StringComparison.Ordinal));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
