# Play-testing War Orchestration

Debug commands for testing War Orchestration in game, and Logistics Core's, which run under it. Insert (or Ctrl+`) opens the dev console;
F10 opens the debug menu.

## War Orchestration

The F10 rows' field names the node; empty is the node nearest the camera. The commands read a copy of every node's stock made in a serial step
(every 10 game seconds and after each command) and queue commands; they never touch the running world, so an outcome shows on the next look.

| F10 row / command | What |
| --- | --- |
| `War Orchestration: node stock`, `wo-stock [node]` | the node's holder, people ready and knocked out, points, fielded squads, its stock by squad type and tier, and the last command's outcome |
| `wo-nodes [filter]` | nodes with stock, most points first (40 lines at most) |
| `War Orchestration: field node squads`, `wo-field [node] [type=<squad type id>]` | fields the node's ready stock (one squad type with `type=`) |
| `War Orchestration: recall node squads`, `wo-recall [node\|all]` | recalls the node's fielded squads (every node's with `all`) |

A node is named by its id (`town:...`), its name in any case, or the only name holding the text.

## Logistics Core

Logistics Core's settings **Simulate trade and war** and **Off-screen raids** (both on; next load) run its trade policy: caravans, war bands,
minor raiders, patrols, contracts and crime off screen. Its `lc` command (Logistics Core `docs/testing.md`):

| Console | Does |
| --- | --- |
| `lc nodes [faction]` | every node (or one faction's): holder, state, food, weapons, armour, facilities working, people ready |
| `lc node [name]` | one node in full: holder, slots, stock, deposits, facilities, people (no name: the nearest) |
| `lc faction <name>` | a faction's nodes, stock, facilities and people |
| `lc goods` | the goods and their prices |
| `lc day [days]` | runs 1 to 30 days of the economy and the policy at once |
| `lc buy <good> <units> [node]`, `lc sell <good> <units> [node]` | the selected character buys from or sells into the node's stock at the catalogue price |
| `lc trade [node]` | caravans on the road: where they left, each drop and its day |
| `lc raids [node]` | raids of the last 14 days and the parties on the road |
| `lc minors` | minor factions: capital, food, treasury, squads |
| `lc squads [faction]` | majors' levy and defence squads |
| `lc crime [node]` | the crime each node feels, its defence, the chance a passing weak caravan is taken |
| `lc contract <raid\|sabotage\|blockade\|assassinate> [node]` | hires the minor raider nearest the node against its holder |

## Things to try

| To see | Do |
| --- | --- |
| a node's stock in the world | `wo-stock stack`, `wo-field stack`, walk to Stack; `wo-recall stack` takes them back |
| deaths reaching the stock | field a node, kill some of its squad, `wo-recall`: `wo-stock` and `lc node` show fewer people |
| a raid's losses, then the squads that are left | `lc contract raid stack`, `lc day 3`, `lc raids stack`, then `wo-field stack` |
| caravans and parties near you | `lc trade <town>` and `lc raids <town>` for the town you stand by |
