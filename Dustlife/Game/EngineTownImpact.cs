// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation.Population;

namespace Dustlife.Game;

/// <summary>
/// <see cref="ITownImpactHost"/> on Meitou 0.40.0's <c>FixtureRegistry</c> (<c>IsRegistered</c>, <c>CanRuin</c>, <c>IsDestroyed</c>,
/// <c>Condition</c>, <c>DamageBuilding</c>, <c>SetRuined</c>). Serial phases only (<c>SlowWorld</c>).
/// </summary>
public sealed class EngineTownImpact(Meitou.Simulation.World world, PopulationData data) : ITownImpactHost
{
    public bool IsRegistered(int site) => site >= 0 && site < data.Sites.Count && world.Fixtures.IsRegistered(site);

    public IReadOnlyList<BuildingInfo> BuildingsOf(int site)
    {
        if (site < 0 || site >= data.Sites.Count) return [];
        var town = data.Sites[site];
        var list = new List<BuildingInfo>(town.Buildings.Count);
        foreach (var b in town.Buildings)
        {
            bool canRuin = world.Fixtures.CanRuin(world, b.Key);
            bool destroyed = world.Fixtures.IsDestroyed(b);
            float cond = world.Fixtures.Condition(b.Key);
            list.Add(new BuildingInfo(b.Key, b.IsGate, b.IsWall, b.IsShop, b.IsBar, destroyed, cond, canRuin));
        }

        return list;
    }

    public bool DamageBuilding(string buildingKey, float amount, int attackerGameFaction) =>
        world.Fixtures.DamageBuilding(world, buildingKey, amount, attackerGameFaction);

    public bool SetRuined(string buildingKey, bool destroyed) =>
        world.Fixtures.SetRuined(world, buildingKey, destroyed);
}
