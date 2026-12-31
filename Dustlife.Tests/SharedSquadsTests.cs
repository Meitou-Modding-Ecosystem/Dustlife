// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Dustlife.Core;
using Dustlife.Game;
using Dustlife.Modules;
using Meitou.Simulation.Factions;

namespace War.Orchestration
{
    /// <summary>A stand-in with the name and members <see cref="WarOrchestrationLink"/> looks for (war.orchestration 0.6.0+).</summary>
    public sealed class RealSquadBudget(int cap = 4)
    {
        public readonly HashSet<string> Keys = [];
        public bool Broken;
        public int Cap => cap;

        public bool Claim(string key)
        {
            if (Broken) throw new InvalidOperationException("broken");
            return Keys.Contains(key) || (Keys.Count < cap && Keys.Add(key));
        }

        public void Release(string key) => Keys.Remove(key);
    }
}

namespace Dustlife.Tests
{
    /// <summary>
    /// War Orchestration's shared limit of real squads: claimed before a band becomes the game's squad, given back once the squad leaves the
    /// world, claimed again after a load, and a save with more squads than the limit keeps them all.
    /// </summary>
    public sealed class SharedSquadsTests
    {
        /// <summary>A world's system that holds the limit in a private field, as War Orchestration's road squads do.</summary>
        sealed class Roads(War.Orchestration.RealSquadBudget? budget)
        {
            public bool Any => budget != null;
        }

        static WarOrchestrationLink Link(War.Orchestration.RealSquadBudget budget, Action<string>? log = null)
        {
            var link = new WarOrchestrationLink(log);
            Assert.True(link.Find([new object(), new Roads(budget)]));
            return link;
        }

        sealed class Host : ISquadHost
        {
            public readonly Dictionary<int, (bool Dead, int Size, Vector2 Pos)> Squads = [];
            public readonly Dictionary<int, string> Tags = [];
            public readonly HashSet<int> LoadedNow = [];
            public readonly List<int> GivenBack = [];
            public bool Refuse;
            int _next = 100;

            public int Spawn(int faction, string template, int home, Vector2 at, Vector2 goal, string tag)
            {
                if (Refuse) return -1;
                Squads[_next] = (false, 8, at);
                Tags[_next] = tag;
                return _next++;
            }

            public void Send(int squad, Vector2 goal) { }
            public (bool Dead, int Size, Vector2 Pos)? Look(int squad) => Squads.TryGetValue(squad, out var s) ? s : null;
            public IEnumerable<(int Squad, string Tag)> Tagged() => Tags.Where(t => Squads.ContainsKey(t.Key)).Select(t => (t.Key, t.Value));
            public bool CanGiveBack => true;

            public bool GiveBack(int squad)
            {
                GivenBack.Add(squad);
                return Squads.Remove(squad);
            }

            public bool Loaded(int squad) => LoadedNow.Contains(squad);
        }

        sealed class Closed : IHandOverGate
        {
            public int Asked;
            public bool MayHandOver(World w, Band band) { Asked++; return false; }
            public void InGame(World w, Band band, bool near) { }
            public void Gone(Band band) { }
        }

        static readonly Vector2 Near = new(60000, 5000), Far = new(-90000, 0);

        static (World W, List<Band> Bands) Marching(int count)
        {
            var w = new World();
            int hn = w.AddFaction(Lore.HolyNation, "Holy Nation", false, false);
            int sk = w.AddFaction(Lore.Shek, "Shek", false, false);
            int stack = w.AddPlace("stack", "Stack", Vector2.Zero, PlaceKind.Base, 3, hn);
            w.AddPlace("squin", "Squin", new Vector2(80000, 0), PlaceKind.Base, 3, sk);
            w.AddModule(new Warfare(new WarfareConfig { SeedGarrisons = false }));
            w.StartNew();
            var bands = new List<Band>();
            for (int i = 0; i < count; i++)
            {
                var b = w.FindBand(w.SpawnBand(sk, 1, BandRole.Invader, new Vector2(60000, i * 10), "warfare"))!;
                w.Send(b, stack, BandRole.Invader);
                bands.Add(b);
            }

            return (w, bands);
        }

        static Squads With(ISharedSquads? shared) => new(Lore.Squads()) { Shared = shared };

        static void Sync(Squads s, World w, Host h, int times, Vector2? at = null)
        {
            for (int i = 0; i < times; i++) s.Sync(w, h, [at ?? Near]);
        }

        [Fact]
        public void Without_it_or_with_an_older_one_only_Dustlifes_own_cap_holds()
        {
            Assert.False(new WarOrchestrationLink().Linked);
            Assert.False(new WarOrchestrationLink().Find([new object(), "a system without a limit", new Roads(null)]));
            var (w, _) = Marching(6);
            var squads = With(null);
            var host = new Host();
            Sync(squads, w, host, 8);
            Assert.Equal(4, squads.SquadOf.Count);
            Assert.DoesNotContain("War Orchestration", squads.Summary(null));
        }

        [Fact]
        public void A_band_waits_while_other_mods_hold_the_limit_and_comes_once_one_is_free()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            budget.Keys.UnionWith(["war.orchestration:caravan:1", "war.orchestration:caravan:2", "war.orchestration:party:3"]);
            var (w, _) = Marching(3);
            var squads = With(Link(budget));
            var host = new Host();

            Sync(squads, w, host, 5);
            Assert.Single(squads.SquadOf);
            Assert.Contains(WarOrchestrationLink.KeyOf(squads.SquadOf.Keys.Single()), budget.Keys);
            Assert.True(squads.HeldByShared > 0);

            budget.Keys.Remove("war.orchestration:party:3");
            Sync(squads, w, host, 1);
            Assert.Equal(2, squads.SquadOf.Count);
            Assert.Equal(4, budget.Keys.Count);
        }

        [Fact]
        public void Dustlifes_own_cap_still_holds_under_a_larger_shared_one()
        {
            var budget = new War.Orchestration.RealSquadBudget(10);
            var (w, _) = Marching(8);
            var squads = With(Link(budget));
            Sync(squads, w, new Host(), 10);
            Assert.Equal(squads.Cfg.MaxSquads, squads.SquadOf.Count);
            Assert.Equal(squads.Cfg.MaxSquads, budget.Keys.Count);
        }

        [Fact]
        public void A_refused_spawn_and_a_closed_gate_keep_nothing()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            var (w, _) = Marching(2);
            var squads = With(Link(budget));
            Sync(squads, w, new Host { Refuse = true }, 2);
            Assert.Equal(2, squads.SpawnRefused);
            Assert.Empty(budget.Keys);

            var gate = new Closed();
            squads.Gate = gate;
            Sync(squads, w, new Host(), 1);
            Assert.Equal(2, gate.Asked);
            Assert.Empty(budget.Keys);
        }

        [Fact]
        public void The_gate_is_not_asked_while_none_is_free()
        {
            var budget = new War.Orchestration.RealSquadBudget(0);
            var (w, _) = Marching(2);
            var gate = new Closed();
            var squads = With(Link(budget));
            squads.Gate = gate;
            Sync(squads, w, new Host(), 3);
            Assert.Equal(0, gate.Asked);
        }

        [Fact]
        public void It_is_given_back_when_the_squad_is_beaten_removed_or_taken_back()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            var (w, _) = Marching(3);
            var squads = With(Link(budget));
            var host = new Host();
            Sync(squads, w, host, 3);
            Assert.Equal(3, budget.Keys.Count);
            squads.Cfg.MaxSquads = 0;                                   // no new ones from here

            var (beaten, squad) = squads.SquadOf.First();
            host.Squads[squad] = (true, 0, Near);
            Sync(squads, w, host, 1);
            Assert.DoesNotContain(WarOrchestrationLink.KeyOf(beaten), budget.Keys);

            var (removed, platoon) = squads.SquadOf.First();
            squads.OnPlatoonEvent(w, platoon, host.Tags[platoon], PlatoonEvent.Removed, default(PlatoonGone) == PlatoonGone.ByMod ? (PlatoonGone)1 : default);
            Assert.DoesNotContain(WarOrchestrationLink.KeyOf(removed), budget.Keys);

            Sync(squads, w, host, squads.Cfg.FarSyncs + 1, Far);
            Assert.Single(host.GivenBack);
            Assert.Empty(budget.Keys);
        }

        [Fact]
        public void A_squad_let_go_in_view_holds_it_until_it_is_out_of_sight()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            var (w, bands) = Marching(1);
            var squads = With(Link(budget));
            var host = new Host();
            Sync(squads, w, host, 1);
            int squad = squads.SquadOf[bands[0].Id];
            host.LoadedNow.Add(squad);
            w.Kill(bands[0]);                                           // its job is done: the band leaves the war, its squad stands
            Sync(squads, w, host, 2);
            Assert.Empty(squads.SquadOf);
            Assert.Single(budget.Keys);

            host.LoadedNow.Clear();
            Sync(squads, w, host, 1);
            Assert.Empty(budget.Keys);
            Assert.Empty(host.GivenBack);                               // let go: an ordinary squad of its faction, not taken out
        }

        [Fact]
        public void After_a_load_the_squads_found_claim_again_and_those_over_the_limit_stay()
        {
            var (w, bands) = Marching(6);
            var before = With(null);
            var host = new Host();
            Sync(before, w, host, 6);
            Assert.Equal(4, before.SquadOf.Count);

            var budget = new War.Orchestration.RealSquadBudget(3);
            budget.Keys.Add("war.orchestration:caravan:1");
            var after = With(Link(budget));
            after.ClaimFound(w, host);
            Assert.Equal(2, after.OverShared);
            Assert.Equal(3, budget.Keys.Count);

            Sync(after, w, host, 3);
            Assert.Equal(4, after.SquadOf.Count);
            Assert.Equal(2, after.WithoutShared);
            Assert.Empty(host.GivenBack);
            Assert.All(after.SquadOf.Values, s => Assert.True(host.Squads.ContainsKey(s)));

            // two leave: the two over the limit get theirs, and still no new band comes
            foreach (var (band, squad) in after.SquadOf.Take(2).ToList()) host.Squads.Remove(squad);
            Sync(after, w, host, 2);
            Assert.Equal(2, after.SquadOf.Count);
            Assert.Equal(0, after.WithoutShared);
            Assert.Equal(0, after.HandedOver);

            budget.Keys.Remove("war.orchestration:caravan:1");
            Sync(after, w, host, 1);
            Assert.Equal(1, after.HandedOver);
        }

        [Fact]
        public void A_new_world_gives_back_the_last_ones_and_nothing_of_other_mods()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            budget.Keys.Add("war.orchestration:caravan:1");
            var link = Link(budget);
            var (w, _) = Marching(3);
            Sync(With(link), w, new Host(), 3);
            Assert.Equal(4, budget.Keys.Count);
            link.ReleaseAll();
            Assert.Equal(["war.orchestration:caravan:1"], budget.Keys);
            Assert.Equal(0, link.Holding);
        }

        [Fact]
        public void With_the_war_off_only_squads_in_sight_hold_one()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            var (w, _) = Marching(3);
            var squads = With(Link(budget));
            var host = new Host();
            Sync(squads, w, host, 3);
            host.LoadedNow.Add(squads.SquadOf.Values.First());
            squads.Idle(host);
            Assert.Single(budget.Keys);
            Sync(squads, w, host, 1);                                    // on again
            Assert.Equal(3, budget.Keys.Count);
        }

        [Fact]
        public void A_call_that_throws_ends_the_link_and_says_so_once()
        {
            var said = new List<string>();
            var budget = new War.Orchestration.RealSquadBudget();
            var link = Link(budget, said.Add);
            var (w, _) = Marching(3);
            var squads = With(link);
            var host = new Host();
            Sync(squads, w, host, 1);
            budget.Broken = true;
            Sync(squads, w, host, 3);
            Assert.False(link.Linked);
            Assert.Equal(3, squads.SquadOf.Count);
            Assert.Single(said);
        }

        /// <summary>The next world without War Orchestration: no link left over, and the last world's squad given back.</summary>
        [Fact]
        public void A_World_Without_The_Limit_Ends_The_Link()
        {
            var budget = new War.Orchestration.RealSquadBudget();
            var link = Link(budget);
            Assert.True(link.Claim(7));
            Assert.False(link.Find([new object()]));
            Assert.False(link.Linked);
            Assert.Empty(budget.Keys);
            Assert.Equal(-1, link.Cap);
        }

        /// <summary>The game refuses a mod whose optional dependency is lower in the mod list, so War Orchestration must stay undeclared.</summary>
        [Fact]
        public void War_Orchestration_Is_Not_Declared()
        {
            using var reader = new StreamReader(typeof(SharedSquadsTests).Assembly.GetManifestResourceStream("meitou.json")!);
            string manifest = reader.ReadToEnd();
            Assert.Contains("pza.dustlife", manifest);
            Assert.DoesNotContain("war.orchestration", manifest);
        }
    }
}
