// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Modules;
using Xunit;

namespace Dustlife.Tests;

/// <summary>The war at a player's town (<see cref="TownThreats"/>): the warning, the wait, the fight, and what is never done.</summary>
public class TownThreatTests
{
    sealed class Relations : IRelations
    {
        public HashSet<int> EnemiesOfPlayer = [];
        public bool Hostile(int a, int b) => false;                              // the attackers meet nobody on the road
        public bool HostileToPlayer(int faction) => EnemiesOfPlayer.Contains(faction);
    }

    /// <summary>The Holy Nation at Stack, the Shek at Squin far away, and the player's town 20,000 from Stack with stores in it.</summary>
    static (World W, TownThreats T, Relations Rel, Place Town, int Hn) Map(int stock = 50, int guards = 0)
    {
        var w = new World();
        w.Cfg.NoSpawnRadius = 0;
        int hn = w.AddFaction("hn", "Holy Nation", false, false);
        int sk = w.AddFaction("sk", "Shek", false, false);
        w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
        w.AddPlace("squin", "Squin", new Vector2(500000, 0), PlaceKind.Base, 3, sk);
        var threats = new TownThreats(new TownThreatsConfig { Attackers = { ["hn"] = (17, 60000), ["sk"] = (9, 60000) } }) { Read = _ => (guards, stock) };
        w.AddModule(threats);
        w.StartNew();
        int id = w.AddPlace("fiefdom:town1", "Haven", new Vector2(20000, 0), PlaceKind.Base, 0, -1, playerOwned: true, real: false);
        return (w, threats, new Relations { EnemiesOfPlayer = [hn, sk] }, w.Places[id], hn);
    }

    static List<ThreatNote> Run(World w, TownThreats t, Relations rel, double fromHour, double toHour)
    {
        var seen = new List<ThreatNote>();
        for (double h = fromHour; h <= toHour; h++)
        {
            w.Advance(h, rel);
            seen.AddRange(t.Drain().Select(n => n.Kind));
        }

        return seen;
    }

    [Fact]
    public void A_new_town_has_its_peace_and_an_attack_is_warned_of_two_days_ahead()
    {
        var (w, t, rel, town, hn) = Map();
        Assert.Empty(Run(w, t, rel, 1, 239));                                    // ten days of peace
        Assert.Equal(0, t.Warned);
        var seen = Run(w, t, rel, 240, 250);
        Assert.Equal([ThreatNote.Warned], seen);
        var (faction, marched, marchAt) = t.AttackOn(town);
        Assert.Equal(hn, faction);                                               // the enemy in reach, not the one 500,000 away
        Assert.False(marched);
        Assert.InRange(marchAt - w.Now, 47 - 10, 72);                            // at least two days from the warning
        Assert.DoesNotContain(w.Bands, b => b.Alive && b.Owner == t.Name);       // nobody on the road yet
    }

    [Fact]
    public void Nobody_who_is_not_the_players_enemy_comes_and_an_enemy_with_nothing_to_gain_stays_home()
    {
        var (w, t, rel, _, _) = Map();
        rel.EnemiesOfPlayer.Clear();
        Run(w, t, rel, 1, 400);
        Assert.Equal(0, t.Warned);
        Assert.True(t.NoEnemy > 0);

        var (w2, t2, rel2, _, _) = Map(stock: 0);                                // enemies, but empty stores and no slavers
        Run(w2, t2, rel2, 1, 400);
        Assert.Equal(0, t2.Warned);
    }

    [Fact]
    public void With_the_player_away_the_besiegers_wait_five_days_then_leave_with_a_tenth_and_the_town_is_still_the_players()
    {
        var (w, t, rel, town, _) = Map();
        var seen = Run(w, t, rel, 1, 240 + 72 + 24 + 130);
        Assert.Equal(ThreatNote.Warned, seen[0]);
        Assert.Contains(ThreatNote.Marching, seen);
        Assert.Contains(ThreatNote.Arrived, seen);
        Assert.True(seen.Count(k => k == ThreatNote.Waiting) >= 3);              // a line a day while nobody comes
        Assert.Equal(ThreatNote.GaveUp, seen[^1]);
        Assert.DoesNotContain(ThreatNote.Sacked, seen);                          // nothing is decided off screen
        Assert.True(town.PlayerOwned);
        Assert.Equal(-1, town.Owner);                                            // never taken
        Assert.Equal(1, t.GaveUp);

        var (w2, t2, rel2, _, _) = Map();
        float share = 0;
        for (double h = 1; h <= 470; h++)
        {
            w2.Advance(h, rel2);
            foreach (var n in t2.Drain()) if (n.Kind == ThreatNote.GaveUp) share = n.Share;
        }

        Assert.Equal(t2.Cfg.AwayShare, share);
        Run(w2, t2, rel2, 471, 500);
        Assert.Equal(-1, t2.AttackOn(w2.Places[^1]).Faction);                    // a week's peace afterwards
    }

    [Fact]
    public void With_the_players_people_there_the_fight_decides_a_sack_or_the_attackers_go_home()
    {
        var (w, t, rel, town, _) = Map();
        var seen = new List<ThreatNote>();
        double h = 1;
        for (; h <= 600 && !seen.Contains(ThreatNote.Arrived); h++) { w.Advance(h, rel); seen.AddRange(t.Drain().Select(n => n.Kind)); }
        Assert.Contains(ThreatNote.Arrived, seen);
        w.PlayerPos.Add(town.Pos + new Vector2(300, 0));                         // the player's people come home

        t.ReportLive(town, 8, 6);                                                // the defenders hold
        w.Advance(h++, rel);
        Assert.Equal(0, t.Sacked);
        t.ReportLive(town, 8, 2);                                                // 8 standing against 2, twice
        t.ReportLive(town, 8, 2);
        w.Advance(h++, rel);
        Assert.Equal(1, t.Sacked);
        Assert.Contains(t.Drain(), n => n.Kind == ThreatNote.Sacked && n.Share == t.Cfg.SackShare);
        seen.Clear();
        for (double end = h + 8; h <= end; h++) { w.Advance(h, rel); seen.AddRange(t.Drain().Select(n => n.Kind)); }
        Assert.Contains(ThreatNote.Left, seen);                                  // some hours of looting, then home
        Assert.Equal(-1, town.Owner);

        var (w2, t2, rel2, town2, _) = Map();
        var seen2 = new List<ThreatNote>();
        double g = 1;
        for (; g <= 600 && !seen2.Contains(ThreatNote.Arrived); g++) { w2.Advance(g, rel2); seen2.AddRange(t2.Drain().Select(n => n.Kind)); }
        w2.PlayerPos.Add(town2.Pos);
        foreach (var b in w2.Bands.Where(b => b.Alive && b.Owner == t2.Name).ToList()) w2.Kill(b);   // the player's people beat them
        w2.Advance(g, rel2);
        Assert.Contains(t2.Drain(), n => n.Kind == ThreatNote.DrivenOff);
        Assert.Equal(1, t2.DrivenOff);
    }

    [Fact]
    public void A_faction_with_no_squad_to_send_never_attacks_and_one_out_of_its_own_reach_does_not_either()
    {
        var (w, t, rel, _, _) = Map();
        t.Cfg.Attackers.Remove("hn");                                            // an enemy next door, but nobody could see its army
        Run(w, t, rel, 1, 600);
        Assert.Equal(0, t.Warned);

        var (w2, t2, rel2, _, _) = Map();
        t2.Cfg.Attackers["hn"] = (17, 10000);                                    // the town is 20,000 away
        Run(w2, t2, rel2, 1, 600);
        Assert.Equal(0, t2.Warned);
    }

    [Theory]
    [InlineData(17, 0, 1)]
    [InlineData(17, 8, 1)]
    [InlineData(17, 16, 2)]
    [InlineData(9, 0, 1)]
    [InlineData(9, 8, 2)]
    [InlineData(25, 8, 1)]
    [InlineData(9, 60, 3)]
    public void The_attack_is_sized_in_people_to_the_guards(int people, int guards, int bands)
    {
        var t = new TownThreats(new TownThreatsConfig { Attackers = { ["x"] = (people, 1) } });
        Assert.Equal(bands, t.PartySize("x", guards));
    }

    [Fact]
    public void Slavers_come_from_a_camp_and_others_only_from_a_base()
    {
        foreach (bool slaver in new[] { true, false })
        {
            var w = new World();
            w.Cfg.NoSpawnRadius = 0;
            int f = w.AddFaction("x", "X", false, slaver);
            w.AddPlace("camp", "Stone Camp", Vector2.Zero, PlaceKind.Resource, 3, f);
            var t = new TownThreats(new TownThreatsConfig { Attackers = { ["x"] = (8, 60000) } }) { Read = _ => (0, 50) };
            w.AddModule(t);
            w.StartNew();
            w.AddPlace("fiefdom:town1", "Haven", new Vector2(20000, 0), PlaceKind.Base, 0, -1, playerOwned: true, real: false);
            var seen = Run(w, t, new Relations { EnemiesOfPlayer = [f] }, 1, 260);
            Assert.Equal(slaver, seen.Contains(ThreatNote.Warned));
        }
    }

    [Fact]
    public void A_modules_own_squads_and_camp_distance_are_used_for_its_bands_only()
    {
        var cfg = new Dustlife.Game.SquadConfig { Templates = { ["hn"] = ("army", "patrol") } };
        cfg.OwnTemplates["townthreat"] = new() { ["hn"] = "small" };
        cfg.OwnCampDistance["townthreat"] = 3600;
        Assert.Equal("army", cfg.TemplateFor("warfare", "hn", true));
        Assert.Equal("patrol", cfg.TemplateFor("warfare", "hn", false));
        Assert.Equal("small", cfg.TemplateFor("townthreat", "hn", true));
        Assert.Null(cfg.TemplateFor("townthreat", "sk", true));
        Assert.Equal(cfg.CampDistance, cfg.CampDistanceFor("warfare"));
        Assert.Equal(3600, cfg.CampDistanceFor("townthreat"));
    }

    sealed class FakeGame : Dustlife.Game.ISquadHost
    {
        public readonly Dictionary<int, (string Template, Vector2 Pos, string Tag)> Squads = [];
        int _next = 1;
        public bool CanGiveBack => true;
        public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag) { Squads[_next] = (template, at, tag); return _next++; }
        public void Send(int squad, Vector2 goal) { }
        public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => Squads.TryGetValue(squad, out var s) ? (false, 8, s.Pos) : null;
        public IEnumerable<(int Squad, string Tag)> Tagged() => Squads.Select(x => (x.Key, x.Value.Tag));
        public bool GiveBack(int squad) => Squads.Remove(squad);
    }

    [Fact]
    public void Besiegers_who_arrived_unseen_become_a_real_camp_while_the_players_people_stand_in_the_town()
    {
        var (w, t, rel, town, _) = Map();
        var seen = new List<ThreatNote>();
        for (double h = 1; h <= 600 && !seen.Contains(ThreatNote.Arrived); h++) { w.Advance(h, rel); seen.AddRange(t.Drain().Select(n => n.Kind)); }
        var cfg = new Dustlife.Game.SquadConfig();
        cfg.Wars.Add(t.Name);
        cfg.OwnTemplates[t.Name] = new() { ["hn"] = "patrol17" };
        cfg.OwnCampDistance[t.Name] = t.Cfg.SiegeOffset;
        var squads = new Dustlife.Game.Squads(cfg);
        var game = new FakeGame();
        squads.Sync(w, game, [town.Pos + new Vector2(-900, 0)]);                 // at the edge of the town nearest the besiegers
        var camp = Assert.Single(game.Squads).Value;
        Assert.Equal("patrol17", camp.Template);
        Assert.Equal(t.Cfg.SiegeOffset, Vector2.Distance(camp.Pos, town.Pos), 1f);
    }

    [Fact]
    public void Peace_before_the_march_calls_it_off_and_a_loaded_save_keeps_the_towns_age()
    {
        var (w, t, rel, _, hn) = Map();
        Run(w, t, rel, 1, 250);
        Assert.Equal(1, t.Warned);
        rel.EnemiesOfPlayer.Remove(hn);
        var seen = Run(w, t, rel, 251, 330);
        Assert.Contains(ThreatNote.CalledOff, seen);
        Assert.Equal(0, t.Marched);

        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) t.Save(bw);
        ms.Position = 0;
        var fresh = new TownThreats(new TownThreatsConfig());
        using (var br = new BinaryReader(ms)) fresh.Load(br, new SaveMap([], []))();
        Assert.Contains("1 known", fresh.Report());
    }
}
