// Dustlife (A-Life for Kenshi) for Meitou: war plans (0.9.0). Author: PZA. Licence: GPLv3 or later.
using Dustlife.Core;

namespace Dustlife.Modules;

/// <summary>An attack being prepared: who, from where, at what, and the earliest hour it marches.</summary>
public readonly record struct WarPlan(int From, int Target, int Faction, int Bands, double MarchAt, bool Known);

/// <summary>A plan the player knew of that ended: it marched, or was called off.</summary>
public readonly record struct WarPlanEnd(int From, int Target, int Faction, bool Marched);

/// <summary>
/// War plans: with <see cref="WarfareConfig.PlanDaysMax"/> &gt; 0 an attack on a held place is planned for some days once its men are
/// gathered, and marches only after that. The gates still apply while it waits, so a plan can be called off. One plan at a time is for sale
/// (<see cref="PlanForSale"/>); whoever gets the written orders knows it (<see cref="RevealPlan"/>). Raid parties and claims on empty
/// places are never planned.
/// </summary>
public sealed partial class Warfare
{
    /// <summary>A plan is worth selling while its march is at least this far off (hours).</summary>
    public const double PlanNoticeHours = 12;
    /// <summary>A plan this long past its day without marching is called off (hours).</summary>
    public const double PlanStaleHours = 72;

    readonly List<WarPlanEnd> _planEnds = [];

    bool Plans => Cfg.PlanDaysMax > 0;

    /// <summary>Every open plan, by the place it starts from.</summary>
    public IEnumerable<WarPlan> OpenPlans(World w)
    {
        for (int i = 0; i < Ps.Count && i < w.Places.Count; i++)
            if (Ps[i].PlanTarget >= 0 && w.Places[i].Owner >= 0)
                yield return new WarPlan(i, Ps[i].PlanTarget, w.Places[i].Owner, Ps[i].InvSize, Ps[i].PlanMarchAt, Ps[i].PlanKnown);
    }

    /// <summary>The plan the written orders are about now: unknown, its march not too close; a town's before a smaller place's, then the soonest.</summary>
    public WarPlan? PlanForSale(World w)
    {
        WarPlan? best = null;
        foreach (var p in OpenPlans(w))
        {
            if (p.Known || p.MarchAt - w.Now < PlanNoticeHours) continue;
            if (best is not { } b) { best = p; continue; }
            bool town = w.Places[p.Target].Kind == PlaceKind.Base, bestTown = w.Places[b.Target].Kind == PlaceKind.Base;
            if (town != bestTown ? town : p.MarchAt < b.MarchAt) best = p;
        }

        return best;
    }

    /// <summary>The player has the written orders: the plan for sale is known from now on. Null when none is.</summary>
    public WarPlan? RevealPlan(World w)
    {
        if (PlanForSale(w) is not { } p) return null;
        Ps[p.From].PlanKnown = true;
        Fired.PlansRevealed++;
        return p with { Known = true };
    }

    /// <summary>The known plans that ended since the last call.</summary>
    public List<WarPlanEnd> TakePlanEnds()
    {
        if (_planEnds.Count == 0) return [];
        var ends = _planEnds.ToList();
        _planEnds.Clear();
        return ends;
    }

    /// <summary>The men are gathered and every gate is open: the attack is planned, and marches some days from now.</summary>
    void OpenPlan(World w, PlaceState s)
    {
        s.PlanTarget = s.InvTarget;
        s.PlanMarchAt = w.Now + 24.0 * w.Rng.Range(Cfg.PlanDaysMin, Cfg.PlanDaysMax);
        s.PlanKnown = false;
        Fired.PlansMade++;
    }

    void EndPlan(World w, int from, bool marched)
    {
        var s = Ps[from];
        if (s.PlanTarget < 0) return;
        if (marched) Fired.PlansMarched++;
        else Fired.PlansCalledOff++;
        if (s.PlanKnown && _planEnds.Count < 32) _planEnds.Add(new(from, s.PlanTarget, w.Places[from].Owner, marched));
        (s.PlanTarget, s.PlanMarchAt, s.PlanKnown) = (-1, -1, false);
    }

    /// <summary>Calls off every plan whose attack was dropped, or that never got under way.</summary>
    void SweepPlans(World w)
    {
        for (int i = 0; i < Ps.Count && i < w.Places.Count; i++)
        {
            var s = Ps[i];
            if (s.PlanTarget < 0) continue;
            if (w.Now > s.PlanMarchAt + PlanStaleHours) Drop(s, true);
            if (s.InvTarget != s.PlanTarget) EndPlan(w, i, false);
        }
    }
}
