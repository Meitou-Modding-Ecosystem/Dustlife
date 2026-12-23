// Dustlife (A-Life for Kenshi) for Meitou: sieges the player can change (0.9.0). Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Modules;

/// <summary>
/// Siege supply (<see cref="WarfareConfig.SiegeSupply"/>). The besiegers live off supply columns from their nearest town: one that arrives
/// lets them stay longer, one that is lost makes them leave sooner, and the second loss ends the siege. A column is a small band
/// (<see cref="BandRole.Traveller"/>), so near the player it is a real squad that can be ambushed. The town lives off its stores: food
/// brought in adds to its endurance, food bought out of it takes away (<see cref="Feed"/>).
/// </summary>
public sealed partial class Warfare
{
    /// <summary>The faction besieging <paramref name="place"/> (its first band's), or -1.</summary>
    static int BesiegerOf(World w, int place)
    {
        Band? first = null;
        foreach (var b in w.Bands)
            if (b.Alive && b.State == BandState.Siege && b.Target == place && (first == null || b.Id < first.Id)) first = b;
        return first?.Faction ?? -1;
    }

    IEnumerable<Band> Besiegers(World w, int place, int faction) =>
        w.Bands.Where(b => b.Alive && Mine(b) && b.State == BandState.Siege && b.Target == place && b.Faction == faction);

    void SupplyClock(World w, Place p, PlaceState s, IRelations rel)
    {
        int f = p.Owner < 0 ? -1 : BesiegerOf(w, p.Id);
        if (f < 0)
        {
            // the siege is over: a column on the road turns back
            if (s.Column > 0 && w.FindBand(s.Column) is { Alive: true, State: BandState.Moving } late && late.Target == p.Id) w.Send(late, late.Home, BandRole.Traveller);
            (s.Column, s.NextColumn, s.ColumnsIn, s.ColumnsLost, s.Fed) = (0, -1, 0, 0, 0);
            return;
        }

        if (s.Column > 0)
        {
            var c = w.FindBand(s.Column);
            if (c is { Alive: true, State: not BandState.Retreat })
            {
                if (c.Target != p.Id) (s.Column, s.NextColumn) = (0, w.Now + 24);       // sent elsewhere (its road was closed)
                return;
            }

            s.Column = 0;
            s.NextColumn = w.Now + Cfg.SupplyEveryHours;
            s.ColumnsLost++;
            Fired.ColumnsLost++;
            LoseSupplies(w, f, c?.Home ?? -1, Besiegers(w, p.Id, f).Sum(b => b.Size));
            foreach (var b in Besiegers(w, p.Id, f))
            {
                b.StayUntil = s.ColumnsLost >= 2 ? Math.Min(b.StayUntil, w.Now) : Math.Min(b.StayUntil, w.Now + (b.StayUntil - w.Now) * Cfg.SupplyLostKeeps);
                b.Morale = Math.Clamp(b.Morale - 0.2f, 0, 1);
            }

            w.Emit(EventType.Info, f, p.Owner, p.Id, c?.Pos ?? p.Pos, 1, "supply_lost", w.Factions[f].Name, p.Name);
            return;
        }

        if (s.NextColumn < 0) { s.NextColumn = w.Now + Cfg.SupplyFirstHours; return; }
        if (w.Now < s.NextColumn || s.ColumnsIn >= Cfg.SupplyMaxColumns) return;
        s.NextColumn = w.Now + 12;                                                       // no column now: look again in half a day
        if (Shortage(w, f).Food >= 1) { Fired.ColumnsNoFood++; return; }
        Place? from = null;
        float bd = float.MaxValue;
        foreach (var o in w.Places)
        {
            if (o.Owner != f || o.Id == p.Id || o.Kind is not (PlaceKind.Base or PlaceKind.Resource) || !InScope(w, o.Id) || Ps[o.Id].Phase > 0) continue;
            if (rel.HostileToPlayer(f) && w.NearestPlayerDist(o.Pos) < w.Cfg.NoSpawnRadius) continue;   // never out of thin air in front of the player
            float d = w.TravelDist(o.Id, p.Id);
            if (d < bd) (bd, from) = (d, o);
        }

        if (from == null || w.FindBand(w.SpawnBand(f, from.Id, BandRole.Traveller, from.Pos, Name, BandTier.Novice)) is not { } col) { Fired.ColumnsNoSource++; return; }
        w.Send(col, p.Id, BandRole.Traveller);
        s.Column = col.Id;
        Fired.ColumnsSent++;
        w.Emit(EventType.Info, f, p.Owner, p.Id, from.Pos, 0, "supply_sent", w.Factions[f].Name, from.Name, p.Name);
    }

    /// <summary>What the lost column carried is gone from the faction's stores.</summary>
    void LoseSupplies(World w, int faction, int home, int men)
    {
        if (Cfg.UseEconomy && Economy.Of(w) is { } e) e.LoseFood(w, faction, men * e.Cfg.FoodPerMan * Cfg.SupplyStayHours / 24, home);
    }

    /// <summary>A column at the end of its road: it feeds its side's besiegers when there are any, and is gone.</summary>
    void ColumnArrives(World w, Band b)
    {
        if (b.Target >= 0 && b.Target < Ps.Count && Ps[b.Target] is var s && s.Column == b.Id)
        {
            s.Column = 0;
            s.NextColumn = w.Now + Cfg.SupplyEveryHours;
            bool any = false;
            foreach (var o in Besiegers(w, b.Target, b.Faction))
            {
                any = true;
                o.StayUntil += Cfg.SupplyStayHours;
                o.Morale = Math.Clamp(o.Morale + 0.1f, 0, 1);
            }

            if (any) { s.ColumnsIn++; Fired.ColumnsIn++; }
        }

        w.Disband(b);
    }

    /// <summary>
    /// Food brought into a besieged place (<paramref name="rations"/> &gt; 0, in the game's nutrition points) or bought out of it (&lt; 0).
    /// Returns the hours its endurance changed, 0 when it isn't besieged or its stores are at their limit.
    /// </summary>
    public double Feed(World w, int placeId, double rations)
    {
        if (!Cfg.SiegeSupply || !double.IsFinite(rations) || w.PlaceById(placeId) is not { Owner: >= 0 } p || placeId >= Ps.Count) return 0;
        var s = Ps[placeId];
        if (s.Phase == 0) return 0;
        int men = Cfg.FeedTownsfolk * Math.Max(1, p.Cap) + w.Bands.Where(b => b.Alive && b.Faction == p.Owner && w.Settled(b, p.Id)).Sum(b => b.Size);
        double hours = 24 * rations / (men * (double)Cfg.RationsPerManDay);
        double fed = Math.Clamp(s.Fed + hours, -24.0 * Cfg.FeedMinDays, 24.0 * Cfg.FeedMaxDays);
        double end = Math.Max(24, s.Endurance + fed - s.Fed), change = end - s.Endurance;
        s.Fed += change;
        s.Endurance = end;
        double t = w.Now - s.Invested;
        if (change > 0)
        {
            Fired.Fed++;
            if (s.Phase == 3 && t < end) { s.Phase = 2; Fired.FedBack++; }
            if (s.Phase == 2 && t < end / 2) { s.Phase = 1; Fired.FedBack++; }
        }
        else if (change < 0) Fired.BoughtOut++;
        return change;
    }

    /// <summary>How many hours the besieged place holds out, and how long its besiegers stay as things are; null when it isn't besieged.</summary>
    public (double Holds, double Stay)? SiegeLeft(World w, int placeId)
    {
        if (!Cfg.Sieges || placeId < 0 || placeId >= Ps.Count || Ps[placeId] is not { Phase: > 0 } s) return null;
        double stay = 0;
        foreach (var b in w.Bands)
            if (b.Alive && b.State == BandState.Siege && b.Target == placeId) stay = Math.Max(stay, b.StayUntil - w.Now);
        return (Math.Max(0, s.Invested + s.Endurance - w.Now), stay);
    }
}
