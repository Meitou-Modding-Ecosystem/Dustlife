# Dustlife for Meitou

> **Version 0.18.3** (2026-12-31, branch `fix-ruin-claims`; 318 unit tests pass):
> Fix factions claiming unowned dead ruins/POIs (e.g. Workshop Complexes / Strange Den):
> (1) **`GameSource.MarkRuins`**: now also marks unowned `TownType.Ruin` (4) and `TownType.Poi` (9) sites (`OrigOwner < 0`) as `Place.Ruin = true` so no faction targets or claims them.
> (2) **`Warfare.FindPatrolTarget`, `Warfare.PostTick`, `Warfare.Tick`**: patrols never target dead ruins, `PostTick` never flips ownership of a `Place.Ruin`, and existing saves recall both `Invader` and `Patrol` bands heading for dead ruins.
>
> **Version 0.18.2** (2026-12-30, branch `port-strawma-pr36`, `e29b798`; 317 unit tests pass; all fuzz targets pass):
> Performance and memory-leak fixes (credit: Strawma, PR #36):
> (1) **Warfare `PostTick` bucketing (`Warfare.cs`)**: sorts settled bands once by `Pos.X` per tick and uses a binary-search window with liveness/state re-checks instead of nested O(Places x Bands) LINQ scans.
> (2) **SlowWorld poll & reflection overhead (`DustlifeSystem`, `GameSource`, `TownWatch`, `SupplyLinesLink`)**: zero-allocation `TownWatch.PollSites`, compiled property getters, `FillPlayerFactions`/`FillPlayerPositions` (preserving the 0.18.1 Fiefdom autonomous-squad exclusion), 10 s retry cooldown when Supply Lines is absent, and cached API delegates.
> (3) **Squad leak fix (`Squads.cs`)**: prunes `_goalOf`, `_farFor`, and `_bands` in `Lose()` and reuses `_leavingDone` in `ReleaseLeft()`.
>
> **Version 0.18.1** (2026-12-30, branch `fiefdom-war`, `3776954`; not yet tried in a game; 306 unit tests pass; 12/12 fuzz targets pass):
> Fiefdom compatibility fixes:
> (1) **City Property self-trade guard (`DustlifePlans.Traded`)**: buying or selling food with your own Fiefdom City Property merchant
> inside a besieged NPC town no longer falls back to the host city and alters its siege food timer.
> (2) **Autonomous resident ring exclusion (`GameSource.PlayerPositions`, `EngineOrders`)**: autonomous/independent squads (such as
> Fiefdom town residents, guards, and City Property staff) are no longer counted as active player positions, so distant Fiefdom towns
> no longer materialize warbands/siege camps or block Shinobi Thieves war-orders stocking.
>
> **Version 0.18.0** (2026-12-29, branch `fiefdom-war`, `19e3677`; not yet tried in a game; 303 unit tests pass; compiles against Meitou
> 0.40.0 and 0.59.0): closes the "conquest on paper" gap and clears the open list:
> (1) **Occupying guards in taken towns** (new setting, ON by default, 9 locales; `Occupation.cs`, `EngineOccupation.cs`): when a faction
> conquers a town that has no matching `OverrideTown` record (or while "Off-screen town takeovers" is off), on Meitou 0.50.0+ the
> defeated owner's non-shop guards are withheld via `WithheldResidents` (keeping shopkeepers/traders active) and the winning faction posts
> real occupying guard squads (`dustlife-occ:`) inside the town while the player is near. If the old owner retakes the town (or an
> override switches it), withheld guards return and the occupying squad stands down.
> (2) **Mid-game new town owners join the war** (`GameRelations.Add`, `TownWatch`, `RegisterMidGameFaction`): a real non-player faction
> that held no placed town at startup and takes one mid-game via a town override is registered into the war and relations immediately
> (and joins the main war + real squads when it takes a base) instead of leaving the town held by nobody.
> (3) **Mod-added faction squad fallback (`overhaul-fit`)**: factions whose own `squads` lists are empty search the rest of the loaded
> data (`SquadsElsewhere`, non-shop/non-resident, >=2 people, ungated first, invader capped at 30 when smaller squads exist).
> (4) **Slavers' Fiefdom warning**: slaver attacks on Fiefdom towns now require town stock and warn `"its stores"` instead of `"slaves"`
> (matching what they carry off while Fiefdom captives are dropped).
>
> **Version 0.17.4** (2026-12-29, branch `fiefdom-war`, `890cca2` + `6e6bf6f`; **on the Workshop, the user's PC and the server since 20:57**
> (Meitou 0.58.0), Dustlife.dll sha256 94b20967..., guard CLEAN; not tried in a game; 298 unit tests pass; compiles against Meitou 0.40.0
> and 0.59.0): two fixes from player reports and logs:
> (1) **Per-tick performance at high game speed** (`890cca2`, a player's report of FPS dropping from 54 to 4 above 1x speed near Squin
> with 264 towns / 78 mods, confirmed in their `log.txt` A/B runs): `DustlifeSystem.SlowWorld` no longer runs `GameSource.Versions`
> (with per-nest `SquadTemplate.From` parsing), `TownImpact.ApplyToLoaded` (`FixtureRegistry` queries on idle loaded towns), uncached
> reflection in `PlayerFactions`, or the full `0..HighWater` `PlayerPositions` scan on every simulation tick; those now run only on
> steer ticks (`SteerTicks = 60`), war steps (`World.StepDue`), or town lifecycle events, with nest holders and reflection properties
> cached and idle loaded towns skipped before querying buildings.
> (2) **Smooth marching for real war bands** (`6e6bf6f`, a player's video of a marching band repeatedly walking and stopping):
> `EngineSquads.Walk` now keeps a member's active `MoveCusOrdered` leg (`KeepWalking`) while it is still heading toward the band's goal
> and farther than `RenewWithin` (350 units) from its current move point, instead of replacing the order and clearing its road/path
> every 60 ticks.
>
> **Version 0.17.3** (2026-12-29, branch `fiefdom-war`, 34fbc43; **on the Workshop, the user's PC and the server since 16:45** (Meitou
> 0.58.0), Dustlife.dll sha256 e7566f42..., guard CLEAN; not tried in a game; 295 unit tests pass; compiles
> against Meitou 0.40.0 and 0.58.0): nobody goes to war over a dead ruin (a player's report: Bloodstamp, a faction of the mod Proving
> Grounds, besieging a Lost Library of the "Second Empire"). A ruin counted as a place that feeds its holder, and a mod-added faction has
> none of the lore limits that keep the big three away. `Place.Ruin` marks the places of a faction that holds only ruins, sends no squad
> anywhere and is in no war (80 on the vanilla map: Second Empire 45, Ancient Ruins 25, Floodland Ruins 4 and a few beasts' lairs). They
> are no target, and an army already at one, or on its way, goes home. The base game's war is identical on six seeds of 60 days.
>
> **Version 0.17.2** (2026-12-29, branch `fiefdom-war`, 32f3427; **on the Workshop since 16:24, on the user's PC 16:24 and the server 16:25**
> (Meitou 0.58.0), Dustlife.dll sha256 876e1f56..., guard CLEAN; not tried in a game; 293 unit tests pass; compiles
> against Meitou 0.40.0, 0.57.0 and 0.58.0): who attacks a Fiefdom town (`TownAttackers`). Only a faction with a real squad to send:
> Holy Nation (Holy Army Patrol, 17 people, not the 58-strong force), United Cities (16), Shek (9), Slave Traders (slave hunters, 8, from
> their camps and farms: they hold no base, so in 0.17.0 they never came), and near their own bases only (30,000) the Cannibals (25) and
> the Southern Hive (9); plus mod-added war factions with squads. In 0.17.0 and 0.17.1 the Cannibals, Southern Hive, Skeleton Legion and
> Fishmen, enemies from the start, could besiege a town with nobody to see. The attack is sized in people to the town's guards (8 plus
> 1.5 a guard, one to three bands). The besiegers sit 3,600 out, so their camp appears also while the player's people are in the town.
> Without "Real squads near you" and "Siege camps near you" nobody attacks. On the real map a new player is in reach of an enemy at 15
> of 140 spots (Cannibals 10, Southern Hive 5); an enemy of all six at 116.
>
> **Version 0.17.1** (2026-12-29, branch `fiefdom-war`, d10b837; out earlier the same day, replaced by 0.17.2; not tried in a game; 282 unit tests pass; compiles
> against Meitou 0.40.0, 0.56.0, 0.57.0 and 0.58.0): who defends a Fiefdom town in the fight count. Fiefdom makes every town squad in the
> owner's faction (found by Executive Overview in its source), so 0.17.0 counted every shopkeeper and farmer as a defender and a big town
> could not be beaten. Now the defenders are the player's own people and the town's guards and captain; residents Fiefdom lists that are
> neither are left out by their lasting id. The captain counts as a guard for the size of the attack too (one band, plus one per eight
> guards, at most three).
>
> **Version 0.17.0** (2026-12-29, branch `fiefdom-war`, on top of 0.16.0; not installed, not released, **not tried in a game**; 282 unit
> tests pass; compiles against Meitou 0.40.0 and 0.56.0): **the war reaches a player's Fiefdom town** (the user: "The war should not pass
> fiefdom"; plan `handoff/docs/dustlife-fiefdom-link-plan-2026-12-29.md`, step 1). New setting "The war reaches your Fiefdom towns", ON by
> default; it does nothing without the mod Fiefdom, which is read by reflection (`FiefdomLink`: `GetTowns`, `GetTownResidents`,
> `GetTownStock`, the `PostTownNews` command), never referenced. A town on one of the player's outposts becomes a place of the war (held
> by nobody, marked the player's, so only the new module `TownThreats` touches it). After 10 days' peace a faction that is the player's
> enemy in the game's relations, with a base within 60,000 and something to gain (slavers: people; others: the town's stores), plans an
> attack and warns 2 to 3 days ahead, on screen and in the town's own news. Its bands march (real squads near the player, as any band),
> camp outside and besiege. Away: they wait 5 days with a line a day, then leave with a tenth of the town stock. With the player's people
> within 7,000: the fight in the game decides; attackers standing in the town two to one over the player's people, twice running, sack it
> for 6 hours and take a fifth of the town stock; beaten attackers are gone; 12 hours with no winner and they go home. The town is never
> taken; a week's peace follows. Stores are taken only from boxes Fiefdom lists as town stock (boxes kept for the player are not in that
> list) and only while loaded. An attack under way at a save is called off at the load; the town's age and peace are saved. Confirmed on
> the way: a player's outpost was never a place in Dustlife, and without Fiefdom's API nothing is added. Not built: captives (left to the
> game's own squads), allies' guards, settlers, city property, multiplayer per clan. Open: whether Fiefdom's residents count as the
> player's people in the fight count.
>
> **Version 0.16.0** (2026-12-29, branch `live-sieges`, from 0.15.3; not installed, not released, **not tried in a game**; 277 unit tests
> pass; compiles against Meitou 0.40.0 and 0.56.0): sieges a player can go and see (a player's report: siege news, nobody fighting in
> the town, then "the town fell"; the user: "no visible fight is truly bad").
> **Live assaults near you** (new setting, ON by default; `LiveSiege`): while the player's people are within 7,000 of a town that is
> ready to fall and the besiegers' real squads are there, the fall waits and the fight in the game decides. The town falls when the
> attackers on their feet within 1,800 of its middle outnumber its holder's people there two to one at two checks running (the holder's
> bands are then sent to their nearest other place); attackers who all die lose their bands, which breaks the siege; after 12 game hours
> with no winner the war's own rule decides again. Found on the way: besiegers that had become real squads took no part in the war's
> own fall rule at all, so such a town could never fall by them.
> **News for someone who goes to look:** at a siege within 30,000 a notice says on which side of the town the besiegers camp and that
> they wait for hunger; "The assault on X has begun" when the squads go in; "The besiegers have beaten the defenders of X". Once in a
> world, when a town changes hands with "Off-screen town takeovers" off, a notice says the town in the game stays as it was.
> **The camp is closer:** 2,600 from the town's middle (was 4,000).
> Not in this branch: `overhaul-fit` (0.15.4, squads for mod-added factions). "Siege camps put up tents and fences" stays off by default
> until it has been looked at in a game.
>
> **Version 0.15.3** (2026-12-28, branch `siege-blockade`, 0d84e6e; **installed on the user's PC 21:14 and the multiplayer server 21:16, on
> the Workshop since 21:17** (item 3861739608, change note: everything since 0.14.2); load check binds up to Meitou 0.56.0, guard CLEAN;
> not tried in a game; 275 unit tests pass): the
> link to PZA's Composer, fixed by the Composer session (branch `composer-waits`, 5aa0a9a, read and merged here). A beat the Composer
> told to wait is proposed again from its RetryAt until it is a go or a no (before, a siege offered outside the peak slot was never
> shown); a town's siege beats end when its siege breaks or it falls, after a load too, and a second besieger no longer overwrites the
> first; a beat's intensity is kept under the Composer's cap (60 on Calm). Beats waiting at a save are not saved. Composer beats are a
> setting, on by default; it does nothing without PZA's Composer.
>
> **Version 0.15.2** (2026-12-28, branch `siege-blockade`, 4dfa142; **installed on the user's PC 2026-12-28 14:47** and on the multiplayer
> server (Meitou 0.56.0), Dustlife.dll sha256 92e8dd03...; load check binds up to Meitou 0.56.0, guard CLEAN; **on the Workshop since 2026-12-28 15:25** (item 3861739608, same DLL); not tried in a game; 271 unit tests pass): beside
> PZA's Supply Lines, food the player sells to a besieged town counts once, in Supply Lines' stock (its `FoodDays` decides the siege).
> Dustlife's own siege stores take no second credit and say nothing when Supply Lines has the town's number; without Supply Lines the
> old rule and its message stand. Both links were read against Supply Lines 0.16.0 and 0.17.0 (ae74396) and agree.
>
> **Version 0.15.1** (2026-12-28, branch `siege-blockade`; not installed, not released, **not tried in a game**; 271 unit tests pass;
> compiles against Meitou 0.40.0 and 0.55.1): the siege camp is laid out by hand (`CampLayout`; the user: "we need tents, barrels,
> wooden fences and walls"), no longer scattered from a vanilla camp record. A ring of split-rail fence (150 units across the middle to
> the fence, 260 for the big camp) with its opening toward the town and a torch post each side; tents at the back, their mouths to the
> fire; a campfire with four camp beds and two stools; barrels and crates. The big camp (two war bands and more) adds a Mercenary Tent as
> command tent, a shade cover, a second fire, two short makeshift walls outside the opening and a mounted crossbow behind each. Sizes are
> the pieces' mesh boxes; each piece stands on the loaded ground and is left out on a cliff. The setting is now "Siege camps put up
> tents and fences". Open, for the game to show: which way the makeshift walls and tents face, pieces on slopes (no tilt yet).
>
> **Version 0.15.0** (2026-12-28, branch `siege-blockade`; not installed, not released, **not tried in a game**; 265 unit tests pass;
> compiles against Meitou 0.40.0 and 0.55.1): two settings, both **off by default**, both need "Siege camps near you".
> **"Siege camps put up beds and fires"**: a siege camp near you is more than its soldiers. The game's own camp furniture (camp beds, a
> campfire, stools; from the second war band on the Mercenary Camp's four spots with shade covers) stands at the camp point in the
> besieger's name, through `NestFurniture.Scatter` / `World.NestBuildings`, and comes down when the siege ends or your people leave. The
> game does not save camp furniture: Dustlife puts it up again after a load. **"Besiegers stop and search"**: a camp that is not your
> enemy stops your people when they come within 700 units carrying food. Its leader walks up (the gate guards' walk-up-and-talk order)
> and demands it. In the talk window two replies are added: hand it over (the food goes into the leader's bags) or refuse. Refusing, or
> still standing there after half a game hour, turns that camp on you through the squad's temporary-enemy memory (that squad only, about
> six game hours; your standing with the faction is untouched). Walking away with the food ends it. Open: whether each faction's camp
> squad opens a talk window at all (without one, the spoken demand and the time limit still decide), camp pieces per faction, multiplayer.
>
> **Version 0.14.4** (2026-12-28, branch `war-fixes-0.14`; not installed, not released, not tried in a game; 260 unit tests pass): the
> United Cities squeeze the Holy Farms again, as in 0.14.2 (the user: "logically if they are to wage a war they still need to drain the
> enemy of resources regardless of how many they have"). The farms-and-mines rule reaches past a doctrine's "only these places" once
> more, and the balance runner's lore check allows the two farms or mines nearest Okran's Shield. 20 runs of 100 days, same seeds, with
> and without: about 5.5 United Cities marches on those farms a run; Okran's Shield as strong (27 against 27.6) and never taken; the
> United Cities hold 10.0 against 11.9 of Bast's 14 places on day 30; Stack fell in 1 run against 0; nobody lost every base. The offline
> runner does not make a town weaker for a lost farm; whether Supply Lines does in a game is not proven in play.
>
> **Version 0.14.3** (2026-12-28, branch `war-fixes-0.14`; not installed, not released, not tried in a game; 260 unit tests pass): the
> United Cities keep to Okran's Shield again. 0.14.1 and 0.14.2 let the farms-and-mines rule reach past a doctrine's "only these places",
> so the United Cities marched on the Holy Farms that supply Okran's Shield; the user: "they have slaves so why do they need to?". The
> rule now leaves such a faction alone, and the balance runner's lore check is back as it was (0 falsifiers). The Shek and the Holy
> Nation still take the farms and mines before a town.
>
> **Version 0.14.2** (2026-12-28, branch `war-fixes-0.14`; not installed, not released, not tried in a game; 260 unit tests pass): **real
> food decides a siege beside PZA's Supply Lines 0.16.0** (its `EconomyApi.FoodDays`, agreed between the two sessions; Supply Lines owns
> the number). A besieged town is "starving" under 3 days of food and "ready to fall" after a day with none; hunger wears its garrison by
> how little it has left. Where Supply Lines has no number (it is not installed, an older version, a place where nobody eats or one it
> keeps asleep) Dustlife's own siege clock runs as before. A raise is paid from a besieged town last. Supply Lines' offline figures:
> Stack, Admag, Heft and Squin run out 9 to 12 days after the siege starts, inside the 6 to 16 days besiegers now stay. Unit-tested
> with a fake food source only; the two mods have not run together with this.
>
> **Version 0.14.1** (2026-12-28, branch `war-fixes-0.14`; not installed, not released, not tried in a game; 259 unit tests pass): **farms
> and mines before the town, for every big faction** (user: "wouldn't the UC/HN try to squeeze those types of places too before marching
> on the actual towns?"). The rule of 0.14.0 fired only where a doctrine names a town in order (the Shek's Stack). Now any target that is
> an enemy town, however it was chosen (order, counter-strike, score), first gives way to the two farms or mines nearest to it that its
> holder still has; the town comes once the attacker holds one of them, or after twenty days. A doctrine's "never" holds. Its "only these
> places" no longer stands in the way of the feeders: the United Cities, who invade nothing but Okran's Shield, now also march on the
> Holy Farms that supply it. The balance runner's lore check was changed to allow exactly that (it counted 110 "falsifiers" in 20 runs,
> all United Cities marches on those farms; 0 after the change). 20 seeds of 100 days: Stack fell in 1 run (0 before), main-war takings
> 3.2 in days 1-30 and 5.5 after, nobody lost every town.
>
> **Version 0.14.0** (2026-12-28, branch `war-fixes-0.14`; not installed, not released, not tried in a game; 258 unit tests pass): five
> fixes from the 100-day server run (review: `dist\server-longrun\results\devlog2\dustlife-review-2026-12-28.md`), in the order a
> player would notice them. Offline balance, 20 seeds of 100 days, minor wars and raids on, before -> after:
> 1. **Room for field bands.** The world's band cap filled with garrisons by day 8 (295 of 300 at home) and nothing could be raised
>    after. The main war's budget is now its share of the cap (0.6), binds with the economy on, and garrisons stop at 0.7 of it. Bands
>    at the end 300 -> 246; raids refused for room 60 -> 0; small wars' takings in days 31-60 about 0.7 -> 7.5 a war (pace 24 -> 96).
> 2. **Sieges that can be won.** Hunger takes a starving garrison's men and heart, a garrison beaten in a place ready to fall flees to
>    its next place (it used to "retreat" into the place it was losing), besiegers stay 6 to 16 days (3 to 10), a town ready to fall
>    stays cut off. Places overrun 4.0 of 35 ready -> 8.0 of 20; main-war takings after day 30: 2.2 -> 6.2. Towns still did not fall
>    in 100 days, and Stack in no run.
> 3. **Hold what was taken.** Up to two bands are sent from the taker's nearest town, kept for the hold week, and no siege starts at a
>    place in its hold time: 6.2 bands sent a run, 0.7 sieges turned back.
> 4. **Farms and mines before the town** (the user's rule): before a doctrine's ordered town, the two farms or mines nearest to it;
>    the town once one of them is held, or after twenty days. Proven by a unit test; the offline runner cannot judge it (there the Shek
>    do not march on Stack in 100 days with or without the rule).
> 5. **Raids.** A raid party that is not home after four days is written off, also when the game runs it as a real squad (one Flotsam
>    party's last man sat in a cage in Rebirth for 95 days and blocked every later raid). Raids sent 4.3 -> 64.7 a run.
> Unchanged in those runs: no faction lost every town, the raiders hold 6 places before and after, 0 falsifiers. Known limits: the
> hunger of fix 2 is Dustlife's own clock (Supply Lines' real food is agreed but not built); the Hub's rules are as they were.
>
> **Version 0.13.1** (2026-12-28, branch `repairs-2026-12-28`; not installed, not released, not tried in a game; 255 unit tests pass): three
> repairs from the mod tie-together review, no new features. (1) With PZA's Supply Lines, a raised band's arms and food are taken across
> the bloc's supplied towns, the band's home first; before, only the home was asked, and when it alone could not pay nothing was taken
> and the band was free. A raise the towns cannot pay in full is counted in the daily log line. (2) War beats go to PZA's Composer 2 with
> their town (`ProposeAt`, `town:<id>`), so its Chronicle link can file them; Composer 1 gets them as before. (3) Without PZA's Chronicle
> the loaded assemblies are looked through once and then at most every ten seconds, not at every step.
>
> **Version 0.13.0** (2026-12-27; installed 2026-12-27 18:50 from 3540847, load check binds Meitou 0.40.0 to 0.53.0, guard CLEAN; not released (the Workshop has 0.12.1), not tried in a game; 252 unit tests pass): **feuds from the game's data**,
> setting "Feuds from the game's data", off by default (a test). With minor faction wars or raids on, who feuds and who raids is read
> from the loaded records instead of Dustlife's own lists, so a faction or town an overhaul mod adds takes part without Dustlife knowing
> its name (`Dustlife/Game/FeudFinder.cs`). It adds no hostility: only factions whose own records name each other at -90 or lower count;
> a default dislike of strangers does not. Two such minor factions with places within 40,000 units feud; feuds fought near each other are
> one minor war, each side's best place there is its home and is never taken, and no two wars share ground. A minor faction that names a
> main-war faction with a place within 26,000 units raids it (farms and outposts before towns; never holds). The Swamp keeps its own rules.
> On the base game the rule finds the hand-made lists again: the south-east (Reavers, Skeleton Bandits, Crab Raiders, Skin Bandits; homes
> Iron HQ, Ark, Crab Town, Skinhouse HQ), the cannibal north (Deadcat, Cannibal Hunters, Cannibals), and the raiders Flotsam Ninjas,
> Berserkers and Band of Bones. Differences: Deadcat's home is Ghost Village, not Old Village; the Berserkers raid the Old Frontlines
> only and the Band of Bones the Shek Ruins only (never a town when a smaller place is in reach). Held back by hand: the Holy Nation
> Outlaws (they lie low). **A faction with no squad that leaves its town stays home**: Mongrel's records name the Holy Nation, but all it
> has is residents, guards and bar guests, so it neither feuds nor raids (the Cannibals fail that test too and are kept by their
> hand-picked squad). **Other mods can change the rules** (`DustlifeRules`, docs/interop.md): allow or forbid a faction, add a feud, set
> a faction's squad, or put a faction in the main war so it can take towns and keep them. A mod without code, or a player, sets the same
> rules with a `dustlife.rules.json` beside the mod's `.mod` file. Found and left out
> by the rule: Western Hive / United Heroes League (their ground lies inside the cannibal war's circle), Crab Raiders / Skin Bandits (out
> of reach). 60 simulated days on the base map: 8 places changed hands in the two wars, every home kept. Not checked against a real
> overhaul mod (none is on this machine); a unit test with made-up modded factions stands in. A band whose war no longer runs in a save
> (a setting turned off, or the wars renamed by this setting) is taken off the map at load, and the log says how many.
>
> **Version 0.12.1** (2026-12-27; installed 2026-12-27 17:10 from 8469c04; on the Workshop since 2026-12-27 (item 3861739608), public GitHub repo not updated; not yet seen in the user's own game; proven on the server: 3 game days with Supply Lines, 129,456 stock answers above zero, 292 raises paid, 77 bands on the move; the raid test's second game run passed on it: a Berserker squad walked into Last Stand, a Flotsam squad fought in Rebirth, both places kept their holder): **the main war runs again beside PZA's Supply Lines.**
> Since the Supply Lines link (0.9.x) Dustlife asked Supply Lines for a place's stock by its bare placement id; Supply Lines knows a place
> as `town:<placement id>` and answered 0 every time. So with both mods running every faction's food and arms read 0, no band could be
> raised, and the main war stood still: nobody marched, patrolled or besieged (the minor wars and raids, which cost nothing, were not
> affected). Found in the first long server run (Meitou 0.53.0, both mods, 62 game hours: 67 bands, all settled, 0 events, "0 raises
> paid" after 78,432 calls). The link now sends the node id, counts stock answers above zero in the daily log line, and warns there when
> every answer is 0. Not yet proven in a game. Also new: test command `dustlife record <name>` (the war as data for a map film),
> `tests/headless/longrun.py` (a long stepped run on Windows or Linux) and `tools/make_runfilm.py`.
>
> **Version 0.12.0** (2026-12-27; not packaged, not installed, not released, not tried in a game; 242 unit tests pass): **minor faction raids**,
> setting "Minor faction raids", off by default (a test). Hit and leave, never hold: a raiding faction sends a small party from its nearest
> place at an enemy place in reach; the party fights whoever defends it, stays three hours and walks home, where it is taken off the map.
> A raid is never a siege and never changes who holds a place. The raiders, each pair -100 in the game's records: the Flotsam Ninjas at
> the Holy Nation (Rebirth first, then the Holy Farms in reach; never a town; a raid that beats Rebirth's guards frees a few prisoners),
> the Berserkers at the Shek from the Berserker Village, the Band of Bones at the Shek from the Exile Camp (never Admag). One raid per
> faction at a time, every four to five days. Near the player a party is its faction's own roaming squad (flotsam patrol, Berserker squad,
> Band of bones squad). Test command `dustlife raid <place>`; a daily log line counts raids sent, fights, wins and why none was sent.
> Dust Bandits against the United Cities is left out: on the base map no United Cities place is within 30,000 units of a Dust Bandit place.
> Balance (20 seeds, 90 days, with and without raids): the raiders hold 6 places at the start and 6 at the end in every run; about 49 raids
> a run, 5 beat the defenders; the Bast front, Okran's Shield and the number of Holy Nation, Shek and United Cities places are unchanged;
> the Shek lose 44 bands a run instead of 21 and the Holy Nation 32 instead of 22, so both rest from the main war more often.
> Real base map, 60 days: 13 Flotsam raids on Rebirth, 2 won, 10 prisoners freed.
>
> **Version 0.11.1** (2026-12-27, installed 2026-12-27 from b3b5433, load check through Meitou 0.53.0, guard CLEAN; on the Workshop since 2026-12-27 (item 3861739608), public GitHub beta since 2026-12-27 (pull request 29); not tried in a game; 237 unit tests pass): a minor war's siege camp
> now **walks in**. It stands at its camp point for 2 game hours (`MinorCampHours`), then goes into the place; at a place with no defender left
> in the war it goes in at once. A minor war's siege near the player's people is also handed over as a real camp, as the main war's are.
> The main war's camps are unchanged (they go in when the place is ready to fall).
>
> **Version 0.11.0** (2026-12-26; installed in the user's game 2026-12-27 from 593a75e, load check PASS on Meitou 0.40.0 to 0.53.0, guard CLEAN; not released; tried only in two forced headless runs on Meitou 0.44.0): **minor faction wars**, setting "Minor
> faction wars", off by default. Small wars by the reference's fast rules between minor factions the game's own records name as enemies
> (-100 each way), off screen: the south-east (Reavers against Skeleton Bandits, Crab Raiders and Skin Bandits; Crab Raiders against Skeleton
> Bandits) and the cannibal north (Deadcat and the Cannibal Hunters against the Cannibals). Camps change hands; a faction's home seat (Ark,
> Iron HQ, Crab Town, Skinhouse HQ, Old Village, The Bastion, Cannibal Capital) is never taken. The 40 hostile pairs that only come from a
> faction being everyone's enemy by default are left out. Balance runs (20 seeds, 90 days, pace 24): about one fight a day in each war, five
> places changing hands in the first month and one or two after, nobody wiped out, the main war's Bast front within noise of the runs
> without them. Near the player a minor war's marching crews become real squads of the faction's own patrol (reaver patrol, Skeleton
> bandits patrol, Crab raiders patrol, skin bandit patrol, cannibal hunter patrol, Cannibal raid 1; Deadcat's Militia), within the same
> limit of 4 squads on the roads; checked against the game's data, not tried in a game. The Flotsam Ninjas' raids on Rebirth are not built.
> 236 unit tests. **One game run** (2026-12-26, build 9bc417b, Meitou 0.44.0 light, new game, marches forced with the test command
> `dustlife feud <place>`): a Reaver crew became a reaver patrol squad 14 s after the player stood by its road, walked to Iron HQ and
> fought there (members marked FIGHTS, the siege told on screen). A Cannibal crew also became a squad (Cannibal raid 1), but in view it
> patrolled about 4.7 km short of Ghost Village for 215 s and never went in: its people drop the march order. After the run the wars
> were limited to the feud's own ground (crews had marched on ruins inside the circle). **Second run** (2026-12-27, build 30ba5cb,
> same set-up): with the walk order renewed at every steer the Cannibal squad (19 in view) reached 607 units from Ghost Village in 35 s
> and became a camp 2,000 from it, the siege told on screen; no fight was seen there in the 52 s watched. The Reaver squad was caught by
> Drifters 3.9 km short of Iron HQ and fought them. Not tried: the other five factions' squads, a camp of a minor war walking in.
>
> **Version 0.10.1** (2026-12-26, load check PASS on Meitou 0.40.0 to 0.52.0; in 0.11.0): with "Off-screen town takeovers" on, a taken town gets the right
> version when the data has several for the same faction (Reactive World's story stages: the Hub, Stack): a version the game would accept now,
> else the first stage nearest the world as it is. Unit tests only; not tried in a game.
>
> **Version 0.10.0** (2026-12-26, commit faaae6a; on the Workshop, item 3861739608, and installed; public GitHub beta updated, pull request 28): war news on screen, siege camps near you, the Swamp gang war (off by default) and modded factions in the war.
> **War news on screen** (setting, on by default): bigger war events from the whole map, and nearby marches, raids and sieges, as the game's own
> notices, at most 3 a step.
>
> The Swamp gang war, setting
> "Swamp gang war", off by default. A second, small war inside the Swamp (25 km round the gang-held places) by the reference's fast rules:
> when Shark changes to another boss's version (Big Grim's fall) the Hounds, Blackshifters, Grayflayers and Stone Rats fight over each
> other's villages, off screen only; the Swamp Ninjas and the Red Sabres fight either way. Turf is the theatre's own (Rot the Hounds, Stone Rat
> Village the Stone Rats, Grayflayer Village the Grayflayers, Mud Town the Blackshifters, the Swamp Villages open ground); Shark is never
> touched and the main war keeps out of the circle. Balance runs (20 seeds, 90 days): about one turf change every two days, four fights a day,
> still moving after day 60 in every run, the main war unchanged. 216 unit tests.
>
> **Siege camps**, setting "Siege camps near you", on by default. A band besieging a place near the
> player's people becomes a real, held squad about 400 m outside it (one a sync, so the camp swells), on its own allowance of 6: camps take none
> of the 4 squads on the roads, none of the squads War Orchestration shares, and are not asked of Rivalry Core. When the town is ready to fall
> the bands walk in as squads. 224 unit tests with a fake game. One game run (Meitou 0.44.0, sieges forced by test commands): camps stayed
> by the town, walked in and fought when it was ready to fall, and the siege news showed. Not tried: a siege that starts by itself, a save and
> load during a siege.
>
> **Version 0.9.9** (branch `modded-factions`, 2026-12-26, packaged, not installed, not released, not tried in a game): a faction added by
> another mod that holds a town joins the war, against the enemies the game gives it; near you its war bands are that faction's own roaming
> squads (setting "Modded factions join the war", on by default). The balance runner has a reference mode (`--reference <time scale>`): the war
> by the reference's rules alone, for comparison; off in the game.
>
> **Version 0.9.8** (branch `wo-shared-squads`, 2026-12-25, installed and on the Workshop, in public `beta` (PR 27): with War Orchestration 0.6.0+ loaded, war bands near you
> count toward the limit of real squads it shares between mods (4), so the roads don't flood. Squads already in a save always stay. Without it nothing
> changes. The mods can be in any order. 212 unit tests. Seen on Meitou 0.44.0 with War
> Orchestration below it: loads, a new band is refused while all 4 are taken, one comes when one is freed).
>
> **Version 0.9.7** (2026-12-25, on the Workshop 2026-12-25 05:20 to 17:38, replaced by 0.9.8: the same, but the game refuses Dustlife when War Orchestration is below it in the
> mod list. Seen on Meitou 0.44.0 with War Orchestration above it: claims, release, a loaded band waiting for room, the count after a save and load).
>
> **Version 0.9.6** (branch `war-plans`, on the Workshop, installed and in public `beta` (PR 23) since 2026-12-24: the World Map markers reach joined players. The server sends the war's sieges, planned
> attacks, marching bands and taken towns with the game's snapshots, and `dustlife status` tells a joined player what the map shows. Turning the war off with
> `dustlife off` also takes its markers off the map. Seen on Meitou 0.44.0: a local server with one joined player, whose map drew the marching bands (the
> server's count and theirs agreed; 21 KB/s in all), and single player on the same path. Sieges, planned attacks and taken towns: unit tests only).
>
> **Version 0.9.5** (branch `war-plans`, 2026-12-23, on the Workshop until 0.9.6, public `beta` PR 22: the whole war band joins a fight. Before, the band protected the first member seen fighting, even
> when you attacked another one, and then most of it stood by; and a member hit on the march who didn't fight back wasn't noticed at all. Headless on
> Meitou 0.44.0: 13 to 15 of 15 fight in every run, before 3 of 15 or none).
>
> **Version 0.9.4** (branch `war-plans`, 2026-12-23, on the Workshop until 0.9.5: a siege's end is told once, when nobody of that faction besieges the town any more
> (aaallleeeccc's report: one "siege broken" for every band that left), and a siege whose besiegers are killed or driven off is now told too: new event
> `siege_broken`. Nine simulated wars of 60 days: 0 false ends, 0 untold ones; before, about 9 in 10 ends were told while others still besieged).
>
> **Version 0.9.3** (on the Workshop since 2026-12-23; branch `war-plans`, 2026-12-23: 0.9.2 below plus TheIvoryDisaster's translations into nine languages (`Dustlife/Locale`); the same code as public `beta`).
>
> **Version 0.9.2** (branch `war-plans`, 2026-12-23, installed 2026-12-23, not on the Workshop; public as 0.9.3 on top of the translations, Dustlife PR 20: when one of a marching war band is attacked, the whole band stops marching and protects them, then walks on (headless on Meitou 0.44.0: 15 of 15 fight, before 1 of 15); new `dustlife squads` command). **Version 0.9.1** (branch `war-plans`, 2026-12-23, installed 2026-12-23 from 102ff72, on the Workshop unlisted as 3861739608, in public PR #18: town takeovers are off by default; with PZA's Supply Lines running, Dustlife leaves mines, farms and ruins to its rebuilding from materials and only repairs towns, which Supply Lines never rebuilds). **Version 0.9.0** (branch `war-plans`, 2026-12-23, on the Workshop unlisted as 3861739608, public PR Meitou-Modding-Ecosystem/Dustlife#18, Meitou >=0.40.0, installed 2026-12-23 from 0bec481, not yet played: **war plans** — an attack on a held town is planned 2 to 4 days ahead, the Shinobi Thieves sell the stolen orders (a new item, so `DustlifeMeitou.mod` must be the one from `tools/make_data_mod.py`), and holding them marks the attack on the World Map; **sieges you can change** — supply columns feed the besiegers and each one destroyed shortens the siege, food sold in the besieged town lets it hold out longer; settings "War plans" and "Siege supply", both on; console `dustlife plans`; **fix:** a war band's squad near the player now keeps marching to its goal, where it used to wander off as soon as it loaded. Seen working in headless runs on Meitou 0.44.0). **Version 0.8.0** (branch `meitou-0.40-hooks`, Meitou >=0.40.0, API 3: real world impact via Meitou 0.40.0's upstream hooks — siege damage & building ruins + peacetime restoration including level-file ruins (`FixtureRegistry.DamageBuilding`/`SetRuined`/`CanRuin`, `ITownLifecycleObserver`, `ITownBuildingObserver`), off-screen town overrides & defeated garrison rehoming (`ApplyTownVersion`, `HoldTown`, `ITownSwitchObserver`, `RehomePlatoon`, `IWorldReady`), and modernized real squads with persisted named `HoldPlatoon`/`SendPlatoon`, direct `DespawnPlatoon` and `IPlatoonObserver`; new settings "Siege damage and ruins", "Peacetime town restoration", "Off-screen town takeovers"; new `dustlife town <town>` console command). **Version 0.7.5** (branch `map-markers-0.7.5`, 2026-12-19, installed: 0.7.4 + 425670c: `DustlifeSystem` implements `IStateHashed` (its hash enters Meitou's state hash) and **world map markers** (`DustlifeMapUi` via `AddMapMarkers` from an immutable `DustlifeView`: sieges, taken towns, marching bands; setting "War on the map")). **0.7.4** (branch `mp-pass`, 2026-12-13: the `dustlife` admin console commands, see "Admin commands"). **0.7.3** (branch `mp-pass`, 2026-12-13, not installed: in multiplayer the war's bands come near every player clan, not just one; single player is unchanged). **0.7.2** (built 2026-12-04, not installed: the TWR and Composer links now bind on their own clock, news or not; 0.7.1-supply 13f123b installed, whose links logged "not found" in a quiet war with both mods loaded). **0.7.1** (installed 2026-11-27 for testing, branch `composer-f0-f1`: 0.7.0 + SpawnPlatoon found by shape for the nightlies, ComposerLink (sieges, falls and marches to PZA's Composer), and a town version with the same holder no longer reported as a taking (Shark); 0.7.0: public PR Meitou-Modding-Ecosystem/Dustlife#7 (2026-11-23, head 2a10272, stacked on #3), not merged, not released: F0 the war told as a story (`WarStory`, the balance runner's `--story`); F1 sieges with endurance and patience (3 to 10 days, about 1 in 10 ends in a fall), a 7-day hold on a place just taken, war host leaders who ride out of a rout, war-weariness with truces; on top of 0.6.0: real squads near the player, TWR's news board and outlaw camps (a test), Rivalry Core's limits; not yet tried in game) · Meitou mod id `pza.dustlife`
>
> Also in 0.10.0: **war news on screen**, setting "War news on screen", on by default. Sieges, places taken and broken sieges from the
> whole map come up as the game's notices; marches and raids only within about 3 km of your people; at most 3 lines per step of the war.
> `dustlife squads` says where each siege camp stands and how far from its town.
>
> **Test run 2026-12-26 (headless Meitou 0.44.0, light mode, siege forced with the test commands `dustlife besiege Bast` and
> `dustlife starve Bast`; build bad4d55):** the siege's news reached the screen (3 notices of 3 events); three camps stood 3,875 to
> 5,193 units from Bast for four minutes with the player beside them (their people are walked back when they stray over 500 units);
> when the town was ready to fall all three walked in and fought in the town. Not tried: a newer Meitou, a siege that starts by
> itself, a save and load during a siege. After the run: a camp on the far side of the town from the player is no longer taken away
> and made again (unit test only).

Dustlife, A-Life for Kenshi, as a [MeitouClient](https://github.com/Meitou-Modding-Ecosystem/MeitouClient) code mod: the whole map stays at
war while the player is elsewhere. Factions hold towns, raise garrisons from what their towns produce, send their surplus to take more, and
lose what they can't feed or defend. Author: PZA. GPL-3.0-or-later.

- Design: [docs/dustlife.md](https://github.com/Meitou-Modding-Ecosystem/RivalryCore/blob/beta/docs/dustlife.md) and the tracking issue
  Meitou-Modding-Ecosystem/RivalryCore#29. The Bast Front: RivalryCore#31.
- It builds on Logistics Core's nodes and edges (Meitou-Modding-Ecosystem/LogisticsCore): every placed town is a node, the game's roads are
  the edges.
- Build and run locally: [docs/play.md](docs/play.md). Setting up the repos: [docs/local-development.md](docs/local-development.md).

## Port order

One step at a time, each with its tests:

1. **The skeleton** (this version): `meitou.json`, the entry, one empty world system.
2. The core world (places, factions, bands, time, combat) and the garrisons and resources, on synthetic-world tests.
   - **2a, done:** the core world (`Dustlife/Core`): places, factions, bands and leaders, time and catch-up, movement, combat with morale
     breaks, battle wounds and the war host's warlord. The random numbers are the reference's bit for bit; every sentence uses the
     reference's keys, so its translations fit. 11 tests; planting six known bugs fails a test each time.
   - **2b, done:** Warfare's foundation (`Dustlife/Modules/Warfare.cs`): garrisons seeded by kind, each faction's band budget from what
     it holds (shrinking evenly at the world's cap), bases raising garrisons back, sieges from the edge, a real town's home guard, and
     who holds each place. 8 more tests; planting seven known bugs fails a test each time.
   - **2c, done:** targets, invasions with mustering and the boldest captains first, patrols, comebacks after losing every base, and the
     lore doctrines (`Dustlife/Modules/Doctrine.cs`): never / only / enemies / order, counter-strikes, hold-and-defend, weak and odds
     gates, war pacing, home keep, skill, and border wars on several fronts with raids. One change from the reference
     (RivalryCore#33): ease-off now stops only the main war; border wars go on. 34 tests; 13 planted doctrine and invasion bugs each
     fail one.
3. **Done:** the economy, animals and slavery (`Dustlife/Modules`), and the balance runner (`Dustlife.Balance`). The runner plays a map
   file (made from the game's data, kept outside the repo) for 90 game days in about 3 seconds:
   `dotnet run --project Dustlife.Balance -c Release -- --map <map.tsv> --runs 100 [--scenario stack|ease]` (`DL_FALSIFIERS=1` prints the
   event behind a broken lore check). Against the reference on the same map, 100 seeds per set-up (C# / C++):

   | | Control | Stack | Ease |
   | --- | --- | --- | --- |
   | UC places on the Bast front at day 90 (of 14) | 10.7 / 10.7 | 10.3 / 10.0 | 9.7 / 9.3 |
   | Bast still moving after day 60 | 96 / 96 | 89 / 94 | 91 / 93 |
   | Stack fell | 10 / 15 | 55 / 43 | 0 / 1 |
   | Lore checks broken | 0 / 0 | 0 / 0 | 1 / 0 |

   The one broken check is the reference's known timing race (1 in 300 there too). Open: Stack falls more often in the stack set-up
   (about 1.7 standard deviations). 40 tests.
   - **3b, done: motives** (`Dustlife/Modules/Motive.cs`, off unless `WarfareConfig.Motives` is set). Every target has a reason and
     every taking says it in the news: the creed's order or counter-strike, hunger (farms when short of food, bases when short of arms),
     grievance (lost in the last three weeks, or held from the start), retaliation, a thinly held neighbour, empty land to work, or a
     patrol that stayed. By default a place with no reason is not a target. Supply roads come with step 4. Balance runner `--motives`,
     100 seeds, control set-up (without / with): UC Bast places at day 90 10.7 / 10.8, still moving after day 60 96 / 95, Stack fell
     10 / 10, lore checks broken 0 / 0. Takings by motive: grievance 55%, opportunity 30%, food 7%, settling 7%, creed under 1% (only
     Stack and Okran's Shield), **no reason 0%** of 2418. 44 tests; three planted motive bugs each fail one.
4. **Done: Logistics Core's graph** (`Dustlife/Core/Roads.cs`). With roads, targets and patrols go by road distance; with cut roads
   (`EconomyConfig.CutRoads`) a place its bloc can't reach from a base by roads its enemies don't block (an enemy town, a siege, or a band
   camped on the road) produces nothing; a faction with no base has no supply line to cut. The town that cuts a road home is a target
   for the new **lifeline** motive. Balance runner `--edges <file>` (Logistics Core's 618 base-game edges, 563 matched to the map file's
   places; the 9 places the old map lacks hold the rest) and `--cutroads`. 100 seeds, motives on (straight / roads / roads + cut roads):
   UC Bast places at day 90 10.8 / 10.6 / 10.6, still moving after day 60 95 / 97 / 97, Stack fell 10 / 11 / 10, lore checks broken 0 / 0 / 0.
   Cut roads cost 275 place-days of output a run, mostly small factions'. **Lifeline never fires in the lore war on the real map**:
   sampled every 15 days, the Holy Nation, the UC and the Shek never had a place cut off (each place has about six roads, so there is a
   way round); the rule is tested on its own. 6 tests; six planted road bugs each fail one.
5. Bands as real platoons through the world hooks.
   - **5a, done: the war in the game** (`Dustlife/Game`, `DustlifeSystem.cs`). The world is built from the game's placed towns and
     factions (`GameMap`, the reference bridge's rules; the balance runner builds through the same code and gives identical results),
     Logistics Core's edges (`Game/Vendor/VanillaEdges.cs`, a copy of LogisticsCore c12ced5 until it ships as a Meitou dependency) and the
     lore set-up (`Game/Lore.cs`, shared with the runner). It runs on the game's clock and relations, writes its bigger news to the log,
     and has four settings (on, motives, cut roads, news). **The save** (`Core/Save.cs`): places and factions by key, so a save loads into
     a changed world; a damaged save is refused before anything changes, and the war starts afresh. A loaded world goes on exactly as
     the one that never stopped (tested on three seeds over 20 days, byte for byte).
   - **5b, done: town changes** (`Game/TownWatch.cs`). When the game changes a town (an override version: Esata dies and Stack becomes
     the Shek's), the place passes to its new holder, the old garrison leaves for its nearest place (or breaks up), and the news says so.
     It reads the towns, so it works on 0.20 (changes at zone load) and on engines with off-screen overrides (at once).
   - Known limits: the base map places only nest markers; the game makes its real nests (camps, animal nests) at run time, out of a
     mod's reach on 0.20, so there are no animal lairs yet. Settings take effect at the next new game or load.
   - **5c, done: real squads** (`Game/Squads.cs`, `Game/EngineSquads.cs`). A marching invader or patrol of the Holy Nation, the UC or the
     Shek, 2.5 to 7 km from one of the player's people (out of view, near enough to meet), becomes the game's squad of its faction's war
     template (`Lore.Squads`: Holy Army force / Patrol, Empire army / small patrol, Shek base attack medium / Shek Patrol; chosen by name,
     because a faction's own squad list holds its civilians), tagged `dustlife:<band>`, held and sent to the band's goal. The band is then
     external: the core neither moves it nor fights it off screen; its position and losses come from the squad; when the squad is close to
     its goal the band arrives as any band does; a beaten squad ends the band. At most four at once, one more per sync. After a load the
     squads are found again by their tags (the engine gives platoons new ids), and an external band whose squad the save no longer has
     was beaten: it is never re-placed, so a killed crew does not come back. Released Meitou has no despawn, so there a squad stays the
     game's for good, which is why only marching bands near the player are handed over. On a Meitou with `DespawnPlatoon`
     (VlcekM/MeitouClient#1173, found by reflection) a squad goes back to Dustlife once it has stayed 9 km from the player's people for
     four syncs, or reached its goal as a stand-in nobody can see; its band walks on in the simulation and isn't handed over again for a
     game day (6 more tests, four planted bugs each caught). Setting "Real squads near you". 4 tests with a fake game;
     four planted bugs each fail one.
   - Not yet: beaten garrisons rehomed as guests (`RehomePlatoon`, newer engines only), raid parties, the Hub theatre, rebuilt ruins
     through world states, and an API for other mods (TheWastelandRemembers' planned incoming events; its rival picker can skip squads
     tagged `dustlife:`).
6. The economy rules, one at a time, each with its falsifier.

## Admin commands

Type `dustlife` in the game's console (Meitou 0.25.0 or later).

| Command | Who may run it | What it does |
|---|---|---|
| `dustlife help` | anyone | lists the commands |
| `dustlife status` | anyone | version, on or off, the war in one line (a joined player: what the server sent for the World Map) |
| `dustlife on`, `dustlife off` | admin | run or stop the war in this world, saved with the world |
| `dustlife reset [--yes]` | admin | start a new war in this world; without `--yes` it only says what would go |
| `dustlife reload` | admin | says there is nothing to re-read (settings are live) |
| `dustlife war` | admin | factions, the places they hold, their war bands |
| `dustlife bands` | admin | war bands by state, and the nearest to the players |
| `dustlife siege [town]` | admin | besieged towns, or one town's holder and besiegers |
| `dustlife squads` | admin | the war bands that are real squads now: each member's order, and who is fighting |
| `dustlife town [town]` | admin | summary of town wear and takeovers, or one town's wear, pending ruins/restores and override hold |

**Who is an admin.** Single player, or the server's own console. In a multiplayer game (Meitou 0.27.1 nightlies), a player whose identity
is a line of `multiplayer/pza-admins.txt` in the server's data folder (`%LOCALAPPDATA%\Meitou` on Windows); the server's `players` list
shows identities (the whole `key_` value; the server log's join line cuts it short). The answer comes back in your faction's messages. Every admin command and refusal is logged on the server.

## Layout

- `engine/`: MeitouClient as a git submodule, pinned to the engine commit the mod builds against. After a pull that moves it:
  `git submodule update --init`.
- `Dustlife/`: the mod's project and `meitou.json`. `Dustlife.Tests/`: its tests (synthetic worlds, no game install needed).
- `meitou.lock.json`: the framework releases the mods build against
  ([framework lock](https://github.com/TheIvoryDisaster/GutenStructure/blob/beta/docs/framework-lock.md)); the Framework update workflow moves it
  to new releases and merges when CI passes ([framework update](https://github.com/TheIvoryDisaster/GutenStructure/blob/beta/docs/framework-update.md)).
- `Play/`: one-click build, deploy and run.
- `tools/`: `refcheck.sh` and `RefCheck/`, the engine-reference check ([docs/refcheck.md](docs/refcheck.md)).
- `Directory.Build.props` imports the engine's, so mods build with the game's settings (warnings are errors).

## Branches

PRs into `beta`; CI (build and tests) must pass. `beta` is promoted to `main` once tested in play, and production goes through a PR to
`release`. A tag `<slug>-v<version>` on `release` publishes the mod's zip (`.github/workflows/release.yml`).
