# War Orchestration (the mod)

`war.orchestration` sits on Logistics Core (`logistics.core`, locked in `meitou.lock.json`; manifest range `>=0.4.0 <0.5.0`). It reads the
nodes and their squad stock through `ILogisticsApi` and fields them in the world. Pure code: `WarOrchestration.mod` ships empty.

## Spawning a node's squads

- A node stands where its placed town is: Logistics Core's vanilla node `town:<InstanceId>` is the population's town site with that instance id.
  A node with no placed town (a mod's own node) cannot be fielded.
- Fielding takes the node's **ready** people that are not already fielded, groups them by squad type and faction (the person's faction, else
  the node's holder) and cuts each group, in person id order, into squads of the type's expected size (`Heads` rounded, at least 1). A group
  whose type has no template (a mod type defined with none), is unknown, or has no faction is left out and named in the outcome.
- Each squad spawns through `PopulationSystem.SpawnPlatoon`: the type's SQUAD_TEMPLATE for that faction, homed at the node's town site,
  at a walkable point 300 to 900 units from the town centre, with no purse, capped at the squad's people. A template that plans fewer members
  fields only that many people; the rest stay in the stock, free to field again.
- The platoon is held in the mod's name (`HoldPlatoon(world, id, "war.orchestration", true)`, saved): it makes no trips, and once loaded
  its members run their template's package.
- Its tag `Platoon.ModTags["war.orchestration"]` is `<node>|<squad type>|<person>,<person>...`, saved with the platoon. Platoon ids are
  new at every load, so `IWorldReady` finds the fielded squads again by their tags; the mod keeps no save of its own.

## Town defenders

- A node is held by a producing faction when its stock holds its holder's defender squads: Logistics Core's role types
  `role:<FACTION id>:CityGuard`, `CityWatch` and `EdgePatrol` (it stocks them for every node of a faction holding a deposit).
- Whenever such a node's town loads (`ITownLifecycleObserver.TownLoaded`), the next serial step fields its ready defenders not yet in the
  field, as above. Other stocked squads (raiders, caravans, workers, the leader's retinue) are fielded only by command.

## Standing the town's guards down

- When a producing faction's town loads, the next tick its own guards stand down (`TownGuards`): withheld through the engine
  (`WithheldResidents`, MeitouClientSandbox PR 226, found by reflection; a build without it logs once and keeps the guards). Never killed or
  despawned: the setting off, the town kept, or the mod gone brings them back, and a save writes them as members.
- Judged by function, not by which mod made them (`GuardRules`), on whichever version of the town is active: squads of the node holder's faction
  whose SQUAD_TEMPLATE runs a guard AI package (a name holding `gate guard`, `guard town`, `guard military patrol base`, `police station`,
  `patrol town 24hr` or `guard building 24hr service law`, or exactly `Patrol map (short range)`) and no package with another job (a name
  holding `corpse disposal`, `sacrifice`, `worker`, `resident`, `squatter` or `refugee`, as Universal Wasteland Expansion's corpse carts and
  mixed barracks run). Police count as the city watch. Turret gunners stand down too (towns have them unevenly); the defenders man the turrets instead ("Turrets" below).
- Of those squads only members stand down, never the squad leader (the Police Chief, captains), a slave, a unique, a character with a conversation
  of its own, or one whose dialogue packages are someone's own (a package shared by fewer than 2 characters, unless the character is rank and file:
  placed 2 or more at a time in some squad). Shops, noble houses, throne rooms, HQs, civilians, prisoners and bar squads other than patrols run
  other packages and stay; so do mods' spawned platoons.
- Other mods keep residents on duty with `IWarOrchestrationApi.KeepResidents(templateId)` / `KeepCharacter(characterId)`, or without depending on
  War Orchestration by tagging the squad or platoon `ModTags["war.orchestration.keep"]`.
- Settings: **Replace town guards** (on; off brings every guard back) and **Towns that keep their guards** (names or node ids, comma separated).
- Each town logs how many stood down, by squad.

## Turrets

- In the late data pass every guard package (by the names above, not a job package) gets a copy, `<package id>-war.orchestration-turrets`,
  that inherits from it and adds the game's "Man the turrets" goal (task 149) to its leader and squad lists, as Universal Wasteland
  Expansion's Turret Gunners package adds it to a town patrol (`TurretPackages`).
- Once a fielded city guard or city watch squad is loaded at a town with turrets, its template's guard packages are swapped for their copies,
  slots kept, through the engine's `SetSquadPackages` (`TurretCrews`). The engine gives each member one free turret of the town, so one
  defender per turret, manned only while enemies are near; the rest fight as usual. Edge patrols man none.

## Barracks boxes

- When the engine fills the storage boxes of a guard squad's home (a barracks) in a producing town of the node's holder, the node's Logistics
  Core stock pays for it (`BarracksStock`, through the engine's `IStockFillFilter`, MeitouClientSandbox PR 227, found by reflection; a build
  without it fills them from the vendor lists as before).
- The squad's vendor lists still pick which weapons and armour; each unit is cut to what the node's `vanilla:weapons` / `vanilla:armour` stock
  pays for (`GoodForItem`) and taken from the stock as it goes in, so looting the boxes drains the town. Anything else the lists rolled (books,
  research, drink, junk) stays as rolled. An empty stock leaves no weapons or armour.
- Same scope as standing the guards down: off with **Replace town guards**, and not in towns that keep their guards. Each fill is logged.

## Deaths and recalls

- Each death of a fielded body kills one person in the stock at once (`ICharacterDeathObserver`; an off-screen fight's dead too), and the
  platoon's tag drops that person at the next serial step. A body stands for the tag's first person no other body has taken yet. Deaths and
  recalls count only the tag's people still in the stock (a save between a death and that step keeps the dead person in the tag).
- A knocked-out body knocks its person out in the stock (`KnockOut`) for the engine's KO timer in whole hours, at least one.
- Recalling despawns the node's fielded platoons (`DespawnPlatoon`). People whose bodies died in the world die in the stock (`Kill`): a loaded
  squad's dead members not reported yet, counted against the squad's people, the last ones of the tag first. A platoon the engine cannot despawn now (its
  characters being made) is kept and reported as busy.
- A fielded platoon removed because it lost an off-screen fight or had nobody left (`PlatoonGone.LostFight`, `NoMembers`) kills all its people
  in the stock. Removed for any other reason, the stock keeps them.

## Road squads

Logistics Core's caravans and parties on the road (`Caravans()`, `Parties()`) take the field as real squads near the player (`RoadSquads`,
setting **Road squads near you**, on by default), every 300 ticks:

- One whose point on its road (its road's two placed towns, `Along` of the way) is between 2.5 and 7 km (25,000 and 70,000 units) of the
  nearest of the player's living people takes the field, nearest first, while the shared budget has room. A road with an end that is not a
  placed town is skipped.
- **Shared budget.** At most 4 real squads at once for every mod's off-screen parties (`RealSquadBudget`). Other mods (Dustlife) claim and
  give back theirs through `IWarOrchestrationApi.ClaimRealSquad` / `ReleaseRealSquad` with a key `<modId>:<name>`.
- **Squad.** The faction's Logistics Core role type (`role:<faction>:<Role>`): a caravan its guarded or weak caravan, a war band city raiders,
  a saboteur or blockader warlords, an assassin the assassination squad, a patrol the edge patrol, any other party bandit raiders; a faction
  without that role uses its bandit raiders. People = points over the type's points a head, at least 1, at most the type's squad size.
- It spawns within 400 units of its road point, held in the mod's name (`HoldPlatoon`), tagged `road|<caravan|party>|<id>|<people>|<standing>`,
  and Logistics Core is told (`Field`): from then on the simulation never fights it. Its stand-in is sent toward the town it walks
  `Toward` (`SendPlatoon`); once loaded its people get a move order there each look, none while one of them fights. A party holding its road
  stays.
- **Settling.** Fewer of its people alive than at the last look scales its points in Logistics Core by the share left (`SettleCaravan`,
  `SettleParty`); none left, or its platoon removed for a lost fight or no members, beats it there (a caravan taken by the player, its goods
  gone).
- **Cargo.** Once a caravan's squad is loaded, its goods go on its people as items, one at a time in turn while they have room: per good the
  item Logistics Core counts as it (`GoodForItem`) whose units per item are nearest 1, its units over that rounded down (`CargoPlan`). A good
  with no item, or past their room, stays in the ledger only. Each look, items its living people no longer carry (looted, dropped, on the
  dead) leave the caravan's goods in Logistics Core; items of a good its people had of their own before count as theirs, so what is taken of a
  good counts against the caravan's first. Kept in the platoon tag `war.orchestration.cargo` (`<squad>|<good>=<items>,...`, then
  `|<good>=<items>,...` of their own when they had any); a squad the engine makes afresh gets its goods again and its old items count for
  nothing; one that comes back with its own people (from out of the world or a save, `Squad.Restored`) keeps the items it was given.
- **Raids.** A war party whose loaded squad comes within 300 m of the town it marched on raids it (`|raid` on its tag). The raid is won once it
  has stood two looks without a fight, lost when it is beaten, and Logistics Core judges it with that outcome (`SettleRaid`). A squad that
  reaches the town unloaded goes back to the simulation, which judges the raid.
- **A fight on the road** (#36). When a caravan takes the field, each party on its road today that would attack it (`Attacks`) takes the field
  too while the budget has room, within 200 m on its own side, and its people are ordered to attack the caravan's nearest people once both are
  loaded.
- **Leaving.** Past 7 km of all the player's people, or once its caravan or party has left the road (arrived, taken), it despawns and goes
  back to the simulation (`Field(..., false)`); a despawn the engine refuses is tried again next look.
- **Load.** Road squads are found again by their tags; a caravan or party Logistics Core says this mod fields with no platoon left counts as
  beaten.

## Debug tools

The `wo-*` commands and the F10 War Orchestration rows, with Logistics Core's `lc` commands, for play-testing: [testing.md](testing.md).

## What's new

Once a world runs, when the mod is newer than the version the player last saw, the shared What's new window (GutenStructure
docs/whats-new.md) lists each release since from `WarOrchestration/changes.json` (newest first). Its X, Esc or a click outside it closes it and keeps
the version in the hidden setting `SeenVersion`. Each player-facing version bump adds an entry at the top.
