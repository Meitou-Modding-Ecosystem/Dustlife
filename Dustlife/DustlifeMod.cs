// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Reflection;
using System.Runtime.Loader;
using Dustlife.Game;
using GutenStructure.Localisation;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace Dustlife;

/// <summary>
/// The mod's entry, named by "entry" in meitou.json (RivalryCore#29): its settings and its world system (<see cref="DustlifeSystem"/>), and
/// in its data phase the stolen orders' name and description in the game's language.
/// </summary>
public sealed class DustlifeMod : IMod, IModDataPhase
{
    /// <summary>
    /// The stolen orders' name as <c>DustlifeMeitou.mod</c> writes it (tools/make_data_mod.py).
    /// </summary>
    internal const string OrdersName = "Stolen War Orders";

    /// <summary>
    /// The stolen orders' description as <c>DustlifeMeitou.mod</c> writes it (tools/make_data_mod.py).
    /// </summary>
    internal const string OrdersDescription = "Marching orders with the seal cut off: which town, how many men, and the day. Somebody will be hanged for "
        + "losing these. Pick them up and the attack is marked on your World Map (the paper is used up).";

    /// <summary>
    /// Renames the stolen orders into the game's language: a record a mod's data file adds is not translated by the game. Nothing in English,
    /// nor when the data file is missing.
    /// </summary>
    public void EditData(ModDataContext context)
    {
        string name = ModText.Get(OrdersName), description = ModText.Get(OrdersDescription);
        if (name == OrdersName && description == OrdersDescription) return;
        if (context.Data.Find(EngineOrders.Record) is null) return;

        var orders = context.Edit(EngineOrders.Record);
        orders.Name = name;
        orders.Flags |= 2;
        orders.Strings["description"] = description;
    }

    /// <summary>
    /// The mod's manifest id.
    /// </summary>
    public const string Id = "pza.dustlife";

    /// <summary>
    /// The world system's name, unique within the mod; it keys the system's save data.
    /// </summary>
    public const string SystemName = "world";

    /// <summary>Rivalry Core's id, an optional dependency.</summary>
    public const string RivalryId = "rivalry.core";

    /// <summary>
    /// War Orchestration's id, an optional dependency. No version range in meitou.json on purpose: a loaded mod outside a range gets Dustlife
    /// refused, and one without the shared limit must leave Dustlife as it is.
    /// </summary>
    public const string OrchestrationId = WarOrchestrationLink.ModId;

    public void Initialize(ModContext context)
    {
        string version = typeof(DustlifeMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        ModText.Register(context);
        context.Log($"v{version} - Dustlife (A-Life for Kenshi) for Meitou, by PZA: the war runs off screen, and its marching bands near you become the game's squads");
        var settings = new DustlifeSettings();
        context.AddSettings(settings);
        // Rivalry Core is optional and read by reflection (RivalryLink): its entry as a plain object, no Rivalry types named here
        object? rivalry = context.HasDependency(RivalryId) ? context.Dependency<object>(RivalryId) : null;
        context.Log(rivalry == null ? "Rivalry Core not loaded: Dustlife's own squad cap only" : "Rivalry Core found: war bands hostile to the player join its limits");
        object? orchestration = context.HasDependency(OrchestrationId) ? context.Dependency<object>(OrchestrationId) : null;
        var shared = new WarOrchestrationLink(orchestration, context.Log);
        if (shared.Linked) context.Log($"War Orchestration found: war bands near you count toward its {shared.Cap} real squads shared by all mods");
        else if (orchestration != null) context.Log("War Orchestration found, but without a shared squad limit (0.6.0 adds it): Dustlife's own squad cap only");
        var admin = new PzaSwitch();
        context.AddSystem("admin", _ => { admin.Off = false; return admin; }, SystemAnchor.End);
        context.AddSystem(SystemName, b => new DustlifeSystem(b.Data, b.Find<PopulationSystem>(), settings, context.Log, rivalry, admin, shared), SystemAnchor.End);
        context.AddUi(new DustlifeMapUi($"{context.Id}.map", settings));

        if (!PzaAdmin.AddConsole(context, DustlifeSystem.AdminUsage, "Dustlife's war: status and admin commands",
                call => PzaAdmin.Console(call, DustlifeSystem.AdminSubcommands, DustlifeSystem.AdminHelp, () => DustlifeSystem.LocalStatus(version, call.Tick, call.Extras))))
            context.Log("console: this Meitou has no mod console commands (0.25.0 adds them)");
        if (context.GetType().GetMethod("RegisterCommand") is not null)
        {
            try { RegisterNet(context); }
            catch (Exception e) when (e is not OutOfMemoryException) { context.Log($"multiplayer: admins can't reach Dustlife on a server ({e.Message})"); }
        }
        else context.Log("multiplayer: this Meitou has no networked mod API; admin commands work in single player only");
    }

    /// <summary>Dustlife.Net.dll (in this mod's folder, built against a Meitou with the API) does the registering. It references this
    /// assembly, so it is loaded by name into this mod's load context.</summary>
    static void RegisterNet(ModContext context)
    {
        var net = AssemblyLoadContext.GetLoadContext(typeof(DustlifeMod).Assembly)!.LoadFromAssemblyName(new AssemblyName("Dustlife.Net"));
        net.GetType("Dustlife.Net.Hook", throwOnError: true)!.GetMethod("Register")!.Invoke(null, [context]);
    }
}
