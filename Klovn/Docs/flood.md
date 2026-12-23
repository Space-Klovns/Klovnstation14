# Flood outbreak

A midround antagonist, ported from the design of [Surf Shack 13 PR #404](https://github.com/peppyrmynt/SurfShack13/pull/404). It spreads through neglected corpses and builds an infestation it must defend, instead of turning healthy crew at once. Crew counter it by recovering bodies, killing infectors, welding vents and burning growth.

It is a rare, high-threat event that comes at most once a round. Both the basic moderate-antagonist event pool and Dynamic's midround pool can start it, under the same player and time limits.

Player-facing rules are in the guidebook (`Resources/ServerInfo/_KS14/Guidebook/Antagonist/Flood.xml`, with its ru-RU copy). Tuning lives in the prototypes (`Resources/Prototypes/_KS14/Flood/`) and component data fields, not here.

## Layout

Code is in `Content.{Shared,Server,Client}/_KS14/Flood/`, grouped by feature:

- `Infection`: infectors, swarms, conversion and carriers. Infectors travel by vent, which is not Flood code: any mob with `KsVentCrawler` can (`_KS14/VentCrawling`). The Flood only refuses it while latched.
- `Forms`: the kinds of body, their abilities and evolution.
- `Biomass`: carpet, construction, doors, growths and spore traps.
- `Hive`: the shared state, objective, leadership, alerts and hive panel.
- `Overseer`: the carpet-bound view and orders.
- `Npc` (server only): AI coordination, weapon choice, ability use and HTN.

Tests are in `Content.IntegrationTests/Tests/_KS14/Flood/`.

## Names

Players read diegetic names; code, prototype ids and admin spawn-menu suffixes use the designations. The guidebook pairs the two.

| Designation | Player-facing name |
| --- | --- |
| Infector | skittering sac |
| Carrier | bloated bladder |
| Constructor | flesh shaper |
| Combat form | lurching puppet |
| Stalker | wiry loper |
| Vanguard | lumbering bulwark |
| Juggernaut | corpse colossus |
| Overseer | rooted mind |
| Scout | drifting presence |

## Feedback

Every Flood sound is made with `KsFloodSounds`, or `variation: 0.125` in YAML, so that it varies noticeably in pitch. Forms and structures answer a hit with wet squelches and a puff of spores (`KsImpactSurface` material `KsFloodFlesh`, shots only), and forms bleed ichor. Order cues go only to the overseer and the Flood players around it.

Where an outbreak starts is chosen, not rolled: `_KS14/SpawnPicker` finds a place crew can reach but are not watching, so the start is fair on any map without mapping. Security and command are kept out by their door access. `KsFloodSpawnSuggestion` markers only raise a place's score. The scout still chooses where to place the overseer, under the same rules at shorter range, and it is placed for them when time runs out, or when the scout has been without a player for a while; with no mind left to move into it, a ghost can take it over.

## Why it works this way

- **A dead host takes time to convert, and revival resets it.** Crew get a window to act.
- **One hive-wide evolution stage.** Carpet anywhere and conversions anywhere count toward the same hive, so alerts and evolution follow that one value rather than mixing per-station and global figures.
- **A swarm spends one member per conversion or revival**, so merging does not waste infectors.
- **Players keep a body.** A player whose infector form is consumed takes over an empty new body.
- **Only a normal death ruptures a carrier.** Gibbing or destroying it outright releases nothing, deliberately.
- **Abilities are predicted where possible**, with a reason shown on refusal. The client only predicts cooldowns for evolving and spawning: it never replaces a player or their mind, and hive-wide checks such as population limits stay on the server.
- **Hive information is kept from players outside the hive.** The hive entity stays on the server. A member's own player holds a copy of its numbers and directive (`KsFloodHiveStatusComponent`), so the window is predicted; growth countdowns and spent bodies go to the Flood and ghosts (`KsFloodHiveInfoSystem`). Latches and swarm sizes go to everyone, as anyone can examine them. A growth shows its countdown by swelling, only to those who have it.
- **AI is separate from the abilities.** AI coordination is advisory; a player-controlled form decides its own actions.
- **AI prefers guns, then grenades, then strong melee weapons**, and falls back on its natural attacks.
- **Only idle AI constructors convert walls**, and only ordinary station walls. Reinforced walls are immune.
- **Losing the overseer counts once its deletion has finished**, so a round cleanup never spawns a new hive.
- **Structures are aimed, within a short reach.** Building underfoot shoved the builder off its own wall. Blocking structures are refused where any mob, alive or dead, is, so bodies are not sealed inside. Spore traps lie off the tile grid with a minimum spacing, and any living mob outside the hive sets them off.
- **Populations, nests and traps are capped** to bound both server load and how far a neglected hive can snowball.
