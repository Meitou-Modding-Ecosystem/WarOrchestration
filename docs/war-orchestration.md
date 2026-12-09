# War Orchestration (the mod)

`war.orchestration` sits on Logistics Core (`logistics.core`, locked in `meitou.lock.json`; manifest range `>=0.2.0 <0.3.0`). It reads the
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

## Deaths and recalls

- Recalling despawns the node's fielded platoons (`DespawnPlatoon`). People whose bodies died in the world die in the stock (`Kill`): a loaded
  squad's dead members, counted against the squad's people, the last ones of the tag first. A platoon the engine cannot despawn now (its
  characters being made) is kept and reported as busy.
- A fielded platoon removed because it lost an off-screen fight or had nobody left (`PlatoonGone.LostFight`, `NoMembers`) kills all its people
  in the stock. Removed for any other reason, the stock keeps them.
- Knocked-out members are not carried back.

## Debug tools

Rows in the F10 menu (the field names the node; empty is the node nearest the camera) and dev console commands. They read a copy of every node's
stock made in a serial step (every 10 game seconds and after each command) and queue commands; they never touch the running world, so an outcome
shows on the next look.

| F10 row / command | What |
| --- | --- |
| `War Orchestration: node stock`, `wo-stock [node]` | the node's holder, people ready and knocked out, points, fielded squads, its stock by squad type and tier, and the last command's outcome |
| `wo-nodes [filter]` | nodes with stock, most points first (40 lines at most) |
| `War Orchestration: field node squads`, `wo-field [node] [type=<squad type id>]` | fields the node's ready stock (one squad type with `type=`) |
| `War Orchestration: recall node squads`, `wo-recall [node\|all]` | recalls the node's fielded squads (every node's with `all`) |

A node is named by its id (`town:...`), its name in any case, or the only name holding the text.
