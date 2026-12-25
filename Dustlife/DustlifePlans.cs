// Dustlife (A-Life for Kenshi) for Meitou: war plans and siege food in the running world (0.9.0). Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using GutenStructure.Localisation;
using Meitou.Simulation;
using Meitou.Simulation.Trading;

namespace Dustlife;

public sealed partial class DustlifeSystem
{
    const int CarriedTicks = 60;
    /// <summary>A lost supply column this near the player's people is told to them (world units).</summary>
    const float TellRadius = 10000;

    EngineOrders? _orders;
    long _nextCarriedTick;
    double _nextStockHour;
    /// <summary>The siege hours food traded since the last step added (or took), by place and by the trading clan's faction.</summary>
    readonly SortedDictionary<(int Place, int Clan), double> _fedNow = [];

    Warfare? WarModule => _war?.GetModule("warfare") as Warfare;

    void StartPlans(Meitou.Simulation.World world)
    {
        _nextCarriedTick = 0;
        _nextStockHour = 0;
        _fedNow.Clear();
        _orders = new EngineOrders(world, data);
        if (settings.WarPlans && !_orders.HasItem) log("war plans: the stolen orders' item is missing (DustlifeMeitou.mod is an old one or not loaded), so no plan can be bought");
    }

    /// <summary>After the war's step: the thieves' shelves, orders the player got hold of, plans that ended, food traded in besieged towns.</summary>
    void StepPlans(Meitou.Simulation.World world, IReadOnlySet<int> clans, List<WorldEvent> fresh)
    {
        if (_war is not { } w || WarModule is not { } war || _orders is not { } orders) return;
        if (w.Now >= _nextStockHour)
        {
            _nextStockHour = w.Now + 1;
            orders.Stock(settings.WarPlans && war.PlanForSale(w) != null, w.PlayerPos);
        }

        if (world.Tick >= _nextCarriedTick)
        {
            _nextCarriedTick = world.Tick + CarriedTicks;
            var readers = orders.TakeCarried(clans);
            foreach (int clan in readers)
                Tell(world, clan, war.RevealPlan(w) is { } p ? PlanText(w, p)
                    : war.OpenPlans(w).Any(x => x.Known) ? ModText.Get("These orders say nothing you didn't know.")
                    : ModText.Get("These orders are out of date: that attack has already marched or been called off."));
            if (readers.Count > 0)
            {
                _nextStockHour = 0;
                DustlifeView.Publish(DustlifeView.Capture(w));
            }
        }

        // a known plan is on every clan's World Map (the view is the world's), so every clan hears how it ended
        foreach (var end in war.TakePlanEnds())
            TellAll(world, end.Marched
                ? ModText.Format("{1} have marched on {2}, as their orders said.", Named(w, end.Faction), w.Places[end.Target].Name)
                : ModText.Format("{1} have called off their attack on {2}.", Named(w, end.Faction), w.Places[end.Target].Name));

        foreach (var ((place, clan), hours) in _fedNow)
        {
            double days = Math.Abs(hours) / 24;
            string much = days >= 0.95 ? DustlifeText.Days(days) : DustlifeText.Hours(days * 24);
            Tell(world, clan, hours > 0 ? ModText.Format("The food you sold lets {1} hold out about {2} longer.", w.Places[place].Name, much)
                : ModText.Format("The food you bought costs {1} about {2} of its siege stores.", w.Places[place].Name, much));
        }

        _fedNow.Clear();
        foreach (var e in fresh)
            if (e.Key == "supply_lost" && w.NearestPlayerDist(e.Pos) < TellRadius)
                foreach (int clan in ClansNear(world, clans, e.Pos, TellRadius)) Tell(world, clan, w.Say(e));
    }

    /// <summary>
    /// The clans with someone alive within <paramref name="radius"/> of <paramref name="at"/>, in faction order.
    /// </summary>
    static List<int> ClansNear(Meitou.Simulation.World world, IReadOnlySet<int> clans, System.Numerics.Vector2 at, float radius) =>
        [.. clans.Where(c => c >= 0 && GameSource.PlayerPositions(world, new HashSet<int> { c }).Any(p => System.Numerics.Vector2.Distance(p, at) < radius)).Order()];

    /// <summary>
    /// Tells one clan (the game's faction <paramref name="clan"/>): in multiplayer the message reaches that clan's players, not the host's
    /// (0.9.7: every message went to the host's clan).
    /// </summary>
    void Tell(Meitou.Simulation.World world, int clan, string text)
    {
        world.PostAbout(clan, text);
        log(text);
    }

    /// <summary>Tells every clan.</summary>
    void TellAll(Meitou.Simulation.World world, string text)
    {
        world.PostAll(text);
        log(text);
    }

    static string PlanText(Core.World w, WarPlan p)
    {
        string faction = Named(w, p.Faction), from = w.Places[p.From].Name, target = w.Places[p.Target].Name;
        string when = DustlifeText.Days((p.MarchAt - w.Now) / 24);
        return p.Bands == 1
            ? ModText.Format("War orders: {1} will march from {2} on {3} in about {4}, with 1 band. It is marked on your map.", faction, from, target, when)
            : ModText.Format("War orders: {1} will march from {2} on {3} in about {4}, with {5} bands. It is marked on your map.", faction, from, target, when,
                p.Bands);
    }

    /// <summary>
    /// Food the player's people trade in a besieged town's shops changes how long it holds out. Only this system's own state changes here (the
    /// engine's rule for a trade observer); the message follows at the next step. A buy-back is the same trade undone, so it counts too.
    /// </summary>
    public void Traded(Meitou.Simulation.World world, in TradeSale sale)
    {
        if (!settings.Enabled || !settings.SiegeSupply || admin?.Off == true || sale.Units <= 0 || _war is not { } w || WarModule is not { } war || _placeOfSite == null) return;
        if (sale.Kind is not (TradeSaleKind.WindowBuy or TradeSaleKind.WindowSell) || data.Items.Info(sale.Record) is not { IsFood: true } food) return;
        // a buy-back's kind is the way the goods went (Meitou: "the item went back the way it came")
        bool sells = sale.Kind == TradeSaleKind.WindowSell;
        var shop = sells ? sale.Buyer : sale.Seller;
        var customer = sells ? sale.Seller : sale.Buyer;
        int site = shop.Squad >= 0 && world.Squads.Find(shop.Squad) is { Town: >= 0 } sq ? sq.Town
            : world.Characters.TryResolveNext(customer.Character, out int slot) ? data.TownAt(world.Characters.Next[slot].Position) : -1;
        if (site < 0 || !_placeOfSite.TryGetValue(site, out int place)) return;
        double hours = war.Feed(w, place, (sells ? 1 : -1) * (double)sale.Units * Math.Max(1, food.Charges));
        if (hours != 0) _fedNow[(place, customer.Faction)] = _fedNow.GetValueOrDefault((place, customer.Faction)) + hours;
    }

    string PlansSummary() => WarModule is not { } war ? "" : FormattableString.Invariant(
        $"war plans: {war.Fired.PlansMade} made, {war.Fired.PlansMarched} marched, {war.Fired.PlansCalledOff} called off, {war.Fired.PlansRevealed} known to the player; {_orders?.LastStock.Holding ?? 0} of {_orders?.LastStock.Shops ?? 0} thief shops hold orders; siege supply: {war.Fired.ColumnsSent} columns sent, {war.Fired.ColumnsIn} arrived, {war.Fired.ColumnsLost} lost; food sold in {war.Fired.Fed} and bought in {war.Fired.BoughtOut} deals");

    /// <summary><c>dustlife plans [give]</c>.</summary>
    string PlansCommand(Core.World w, string[] words)
    {
        if (WarModule is not { } war) return "no war module";
        if (words.Contains("give"))
            return _orders is not { HasItem: true } o ? "the orders' item is missing (DustlifeMeitou.mod)" : o.Give(_clanSet) ? "war orders are in your bag" : "no room";
        var all = war.OpenPlans(w).OrderBy(p => p.MarchAt).Select(p => FormattableString.Invariant(
            $"{Named(w, p.Faction)}: {w.Places[p.From].Name} on {w.Places[p.Target].Name}, {p.Bands} bands, in {(p.MarchAt - w.Now) / 24:0.0} days{(p.Known ? " (known)" : "")}")).ToList();
        return all.Count == 0 ? "no attack is planned" : string.Join("; ", all);
    }
}
