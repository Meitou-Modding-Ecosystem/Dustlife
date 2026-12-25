// Dustlife (A-Life for Kenshi) for Meitou: the stolen war orders in the live world (0.9.0). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace Dustlife.Game;

/// <summary>
/// The written orders are a MAP_ITEM record in DustlifeMeitou.mod (made by <c>tools/make_data_mod.py</c>) in no vendor list: Dustlife puts one
/// in each Shinobi Thieves shop while a plan is for sale and takes it back when none is (after PZA's Supply Lines' stolen route). A shelf is
/// left alone while one of the player's people stands near its trader: the trade window keeps its own copy of the goods. Serial phases only.
/// </summary>
public sealed class EngineOrders(Meitou.Simulation.World world, PopulationData data)
{
    public const string Record = "1-DustlifeMeitou.mod";
    public const string ThievesFaction = "14491-rebirth.mod";
    /// <summary>World units (10 to a metre).</summary>
    const float NearTrader = 1000;

    readonly int _thieves = data.FactionIndex(ThievesFaction);

    /// <summary>False when the data file isn't loaded: plans go on, but no orders are for sale.</summary>
    public bool HasItem { get; } = data.Db.Find(Record) is { Type: FcsRecordType.MapItem };

    /// <summary>The thieves' shops in the world at the last <see cref="Stock"/>, and how many hold the orders.</summary>
    public (int Shops, int Holding) LastStock { get; private set; }

    public void Stock(bool onSale, IReadOnlyList<Vector2> players)
    {
        int shops = 0, holding = 0;
        if (HasItem && _thieves >= 0)
            foreach (var sq in world.Squads.All)
            {
                if (sq.Faction != _thieves || sq.Shop is not { Building: not null } shop) continue;
                shops++;
                bool has = Held(shop) is not null;
                if (has != onSale && !PlayerNear(sq.Id, players)) has = onSale ? Put(shop) : !TakeOff(shop);
                if (has) holding++;
            }

        LastStock = (shops, holding);
    }

    bool PlayerNear(int squad, IReadOnlyList<Vector2> players)
    {
        if (players.Count == 0) return false;
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { } c || c.SquadId != squad) continue;
            var at = new Vector2(table.Next[s].Position.X, table.Next[s].Position.Z);
            foreach (var p in players)
                if (Vector2.DistanceSquared(at, p) < NearTrader * NearTrader) return true;
        }

        return false;
    }

    (Inventory Box, ItemInstance Item)? Held(Shop shop)
    {
        foreach (var id in shop.Containers)
            if (world.Fixtures.Find(id) is { Contents: { } box })
                foreach (var item in box.Items)
                    if (item.Record == Record) return (box, item);
        return null;
    }

    bool Put(Shop shop)
    {
        foreach (var id in shop.Containers)
            if (world.Fixtures.Find(id) is { Contents: { } box } && data.Items.Create(Record) is { } paper && box.Add(paper)) return true;
        return false;
    }

    bool TakeOff(Shop shop)
    {
        while (Held(shop) is { } h)
            if (!h.Box.Remove(h.Item)) return false;
        return true;
    }

    /// <summary>
    /// Uses up every copy the player clans' people carry, bags included, bought or stolen; the clans (game factions) whose people had one, in
    /// faction order, so each is told what its own copy said.
    /// </summary>
    public IReadOnlyList<int> TakeCarried(IReadOnlySet<int> clans)
    {
        if (!HasItem) return [];
        var readers = new SortedSet<int>();
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Inventory: { } inv } c || !clans.Contains(c.Faction)) continue;
            bool any = TakeFrom(inv);
            foreach (var bag in inv.CarriedBags()) any |= TakeFrom(bag);
            if (any) readers.Add(c.Faction);
        }

        return [.. readers];
    }

    static bool TakeFrom(Inventory inv)
    {
        bool any = false;
        for (int i = inv.Items.Count - 1; i >= 0; i--)
            if (i < inv.Items.Count && inv.Items[i] is { Record: Record } paper && inv.Remove(paper)) any = true;
        return any;
    }

    /// <summary>Puts a copy in the first player character's bag (the console's <c>dustlife plans give</c>, for tests).</summary>
    public bool Give(IReadOnlySet<int> clans)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { Inventory: { } inv } c && clans.Contains(c.Faction) && data.Items.Create(Record) is { } paper) return inv.Add(paper);
        return false;
    }
}
