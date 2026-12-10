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

## Deaths and recalls

- Each death of a fielded body kills one person in the stock at once (`ICharacterDeathObserver`; an off-screen fight's dead too), and the
  platoon's tag drops that person at the next serial step. A body stands for the tag's first person no other body has taken yet.
- A knocked-out body knocks its person out in the stock (`KnockOut`) for the engine's KO timer in whole hours, at least one.
- Recalling despawns the node's fielded platoons (`DespawnPlatoon`). People whose bodies died in the world die in the stock (`Kill`): a loaded
  squad's dead members not reported yet, counted against the squad's people, the last ones of the tag first. A platoon the engine cannot despawn now (its
  characters being made) is kept and reported as busy.
- A fielded platoon removed because it lost an off-screen fight or had nobody left (`PlatoonGone.LostFight`, `NoMembers`) kills all its people
  in the stock. Removed for any other reason, the stock keeps them.

## Debug tools

The `wo-*` commands and the F10 War Orchestration rows, with Logistics Core's `lc` commands, for play-testing: [testing.md](testing.md).
