# The Flood

A midround antagonist, ported from the design of [Surf Shack 13 PR #404](https://github.com/peppyrmynt/SurfShack13/pull/404). It spreads through neglected corpses and builds an infestation it must defend, instead of turning healthy crew at once. This is the contributor's guide: how it plays, where it lives in the code and why it is shaped that way.

Player-facing rules are in the guidebook (`Resources/ServerInfo/_KS14/Guidebook/Antagonist/Flood.xml`, with its ru-RU copy). Tuning lives in the prototypes (`Resources/Prototypes/_KS14/Flood/`) and component data fields, not here.

## A round

1. **The event.** `KsFloodOutbreak` is a rare, high-threat event that comes at most once a round. Both the moderate-antagonist event table and Dynamic's midround pool can start it, under the same player and time limits.
2. **The spawn.** The rule picks a place on the station's largest grid that crew can reach but are not watching, and puts a ghost role there. It keeps trying while the event lasts, and on its last attempt takes the best open floor even if crew are near or watching, so the event is never lost.
3. **The scout.** Whoever wins the raffle is a drifting presence that moves through walls, looks for a nest and takes root as the overseer. If time runs out, or the scout is left without a player, it is placed for them, on any open floor if a few tries find no fair place.
4. **Spread.** Infectors convert bodies, constructors build, growths release carriers. Conversions and carpet raise the hive's stage, which unlocks evolutions and triggers station alerts.
5. **End.** `KsFloodOutcomeSystem` looks at the balance every `checkInterval`:
   - **Evacuation.** Once living forms aboard, sacs and pods aside, outnumber the living crew aboard, the shuttle is called. This happens once a round, and the crew can recall it.
   - **Takeover.** Once no crew is alive anywhere, the round ends as a Flood victory. It has to stay that way for `takeoverDelay`. Crew means living humanoids that are some player's, those in critical condition and those whose player lost connection too, but not those in cryosleep.
   - **All clear.** Once nothing is left that the Flood could grow back from, the stations that had been warned are told so and the round goes on. If the Flood returns, another all-clear can follow, but the shuttle is not called a second time, and only a game rule's new outbreak can take over.

   Evacuation needs the outbreak to have seen `minimumCrew` alive at once. A takeover needs it to have seen any crew at all, and, while `takeoverNeedsRule` is on, only counts for an outbreak that a game rule such as `KsFloodOutbreak` started: forms an admin spawned don't end the round. The round-end text says whether the Flood took over, was contained or was still spreading, and how many hosts it converted.

## Names

Players read diegetic names; code, prototype ids and admin spawn-menu suffixes use the designations. The guidebook pairs the two.

| Designation | Player-facing name | Role | How it comes to be |
| --- | --- | --- | --- |
| Scout | drifting presence | picks where the outbreak begins | the event's ghost role |
| Overseer | rooted mind | leads the hive | the scout taking root, or a constructor succeeding it |
| Infector | skittering sac | latches onto bodies and converts them | spawned, or burst from carriers and spore traps |
| Combat form | lurching puppet | basic fighter, uses station weapons | converted humanoids and monkeys |
| Carrier | shambling pod | bursts into infectors | converted animals, evolution, growths |
| Constructor | flesh shaper | builds the nest | evolution from a combat form, or the overseer |
| Stalker | wiry loper | fast, fragile hunter | evolution from a combat form |
| Vanguard | lumbering bulwark | slow, tough defender | evolution from a combat form |
| Juggernaut | corpse colossus | heavy breaker | admin spawn only |

`combat_armed.yml` also has armed combat form variants, for spawning with weapons in hand.

## Gameplay

### Infection

- An infector latches by attacking. It can take a corpse, someone in critical condition or a living host. It refuses anything without a body and blood (such as borgs and mechs), the Flood itself and anyone inside a container.
- It bites a living host until they die, then converts the corpse. A living host can shake it off, and a player's infector can let go. Reviving the victim restarts the conversion.
- A shot aimed at a latched infector passes its host, so crew can shoot it off. Its hitbox grows to the whole drawn sac while it is attached.
- Humanoids and monkeys become combat forms that look like their species; other suitable animals become carriers. A converted player keeps playing in the new form.
- Converting spends the infector. A player infector moves into the new body if it has no mind. A swarm (merged infectors) spends one member instead.
- An infector can instead revive a fallen combat form, once per body. This adds no conversion to the objective.
- Infectors travel between unwelded vents on one pipe network, but not while latched.
- Every form sees in the dark by itself: an amber tint that fades in and out as a player enters or leaves the body (`PhosphorNightVision` with `animation: Fade`), not the visor wipe and green of worn goggles.

### Hive, overseer and leadership

- The hive is one shared state for the round: converted hosts, stage, population cap and the overseer's directive. A stage is reached by carpet or by conversions, whichever comes first, and is never lost.
- Members speak on the chorus (the `KsFlood` radio channel) in their own language, and open **Hive status** for the numbers and directive.
- The overseer stands on carpet and can look through a view that moves over connected carpet. While viewing, its abilities act at the view. Its body stays behind.
- It can grow carpet and growths, spawn constructors and infectors, set the directive, and **Direct the hive** to send free AI forms to a floor tile or against a target: anything alive of a faction the Flood is hostile to, the same rule the free forms fight by. Pointing at such a target also gives the order.
- Losing the overseer makes members recoil, then move slowly and lose the chorus until the hive recovers. After that a constructor may become the new overseer.

### Biomass and structures

"Biomass" is all Flood tissue: carpet, walls, membranes, doors, growths and spore traps.

- Carpet spreads by itself from the tiles that forms and growths lay. The Flood heal on it.
- Carpet grows under open firelocks, holofans and plastic flaps (`KsFloodPermeable`), and on tiles with a thin window, windoor or edge firelock, but never across the closed side of one. Closed firelocks, whole-tile doors and lattice stop it. Barriers and doors of the Flood's own still need a tile free of all of these.
- Carpet slowly turns the airlocks beside it into flesh doors (`doorDigestion` on `KsFloodHive`). Examining the door shows it, and clearing the carpet beside it undoes the progress. Without a living form it stops.
- Turning walls, windows and airlocks into biomass, by carpet and by constructors, speeds up with the carpet alive now, up to `maxConversionSpeed`, and slows again as it is burned.
- External, shuttle and high-security airlocks and windoors are never converted (`KsFloodUnconvertible`).
- Constructors grow carpet, barriers, doors and spore traps within a short reach. From a later infestation stage (`minimumStage` on the build action) they can also grow a reinforced wall. Idle AI constructors also turn ordinary station walls into flesh walls, ordinary windows into see-through flesh windows and airlocks into flesh doors. From the stage that lets them grow a reinforced wall, they also turn reinforced station walls into reinforced flesh walls, at half the pace (`duration` on that entry). What they convert, into what, how long it takes and which build action sets the stage is the `conversions` list on `KsFloodWallConverter`. They pass over walls on another grid, and leave one they cannot reach or work on alone for a while (`ignoreDuration` on `KsFloodWallConverter`), which starts again each time they give up on another, so that many such walls cannot keep them from the rest. So is a door that somebody, dead or alive, is still in `occupiedPatience` after the work is done.
- Doors open only for the Flood and close themselves.
- A growth releases carriers on a timer, lays carpet around itself and gives off gas until the air around it reaches `maxPressure`. The Flood and ghosts see it swell as the next carrier nears, and go dull while release is paused.
- A spore trap swells when a living creature outside the hive steps on it, then bursts into infectors and a small cloud of spores. Destroying it lets out the cloud alone.

### AI

Forms with no player, and those whose player has disconnected (until they reconnect), run HTN plans (`Npc/root.yml`), in the order of its branches: overseer orders, then fighting and their own work, then idling. A hive-wide pass hands out a shared enemy, a corpse per infector and guards for nests. AI fighters fetch better weapons, preferring guns, then grenades, then strong melee weapons, and otherwise use natural attacks. AI constructors and overseers use their production actions, but make no more sacs while enough are near (`nearbyInfectorLimit` on `KsFloodAbilityUser`), and AI carriers rupture beside prey.

Guarding is decided from the nest's side (`KsFloodCoordinationSystem.Guard.cs`), as fighters that settled by whatever they idled beside left some nests bare and stood in crowds at others:

- Overseers and growths carry `KsFloodNest`, with how many guards they want and their `importance`. On each grid, at most `maxGuardShare` of the AI fighters guard at all (`KsFloodHive`), handed out one at a time to where the next guard is worth most. Guards move when a more important nest goes short, but only once it has found somebody who can come.
- A nest calls the fighters with the shortest walk to it, from up to `recruitRange` steps away. One that finds no way there drops the post, and that nest leaves it alone for `unreachableNestDuration`, as the search takes any door or table for passable.
- Posts are spread over the ways in: the ways are followed inwards from `approachRange` steps out to where a guard could stand in sight of the nest. Doorways are kept free, and one-tile passages too unless there is nothing else.
- Harm to a nest, or to a guard at it, alarms it: it wants `alarmedGuards` for a while, and all its guards but one, picked from those at the nest when the alarm starts, go to where the attacker was. Seeing an enemy alarms nobody, or one runner could draw off every guard.
- A guard keeps its nest through a fight. Led further than `chaseRange` away, it breaks off and goes back, fighting only what is within reach or near the nest. It then stays for `chaseRest`, longer while it still sees who led it away, so that it cannot be led off again at once.

The pass lays out one nest and makes one search for fighters at a time, so its searches do not grow with the hive.

Where more idle sacs, pods or fighters share an area than `foraging.crowdLimit` on their `KsFloodAssignment`, the coordination pass sends the surplus off in small groups to open floor some way away, preferring places without carpet and far from other idle forms. Orders, enemies and bodies come first. The pass picks from a few random places and makes one search at a time, and a form that finds no way there drops the place.

### What crew can do

Recover bodies before infectors find them, shake off or shoot latched infectors, revive victims, weld vents, burn carpet and growths (fire hurts the Flood more), avoid swelling spore traps, and kill the overseer to buy a recovery period. Destroying or gibbing a carrier outright releases nothing. Station alerts report the hive's stage.

## Code

### Folders

Code is in `Content.{Shared,Server,Client}/_KS14/Flood/`, grouped by feature:

- `Infection`: latching, feeding and conversion.
- `Swarm`: merging infectors.
- `Carrier`: rupture, and the release of infectors and spores.
- `Forms`: kinds of body, looks, abilities, evolution and body replacement.
- `Biomass`: carpet, construction, doors, growths, spore traps and gas.
- `Hive`: shared state, outcome, outbreak rule, spawn site, objective, leadership, succession, alerts and the hive window.
- `Overseer`: scout, view, orders and Flood-only visibility.
- `Tiles`, `Labels` (client): which tiles the Flood can use, and world text.
- `Npc` (server only): coordination, weapon choice, ability use and HTN.

These generic features came with the Flood and do not depend on it:

- `_KS14/VentCrawling`: any mob with `KsVentCrawler` can travel the pipes. The Flood only cancels `KsCanEnterVentEvent` while latched. The server puts crawlers in and takes them out; travel is predicted from the route and the time (`KsSharedVentCrawlingSystem`).
- `_KS14/SpawnPicker` (server): `KsSpawnPickerSystem` chooses a fair place for something hostile to start, using `KsSpawnReachableSystem` for what can be walked to. The Flood feeds it through `KsFloodSpawnSiteSystem`, with settings on the scout's `KsFloodScoutRole`.
- `_KS14/Weapons/AimedApart`: a shot aimed at a `KsAimedApartFromMount` creature passes the mob it is parented to, and other shots pass the creature while that mob stands. Infectors have it.
- `_KS14/Weapons/Melee`: `KsMeleeImmuneTo` keeps listed attackers from striking or shoving its owner, and their wide swings pass over it; Flood creatures list `KsFloodKin`. `KsShoveOrSwing` gives an unarmed creature both the shove and the wide swing.
- `_KS14/Weapons/Ranged`: `KsUnsteadyAim` widens the spread of guns held by a body while a player controls it. Combat forms have it.
- `_KS14/ChatLine`: `KsChatLineSystem` prints a line in players' chats, each in their own language.

### Who owns what state

| State | Where | Who receives it |
| --- | --- | --- |
| Round-wide hive | `KsFloodHiveComponent`, a nullspace entity, `[Access]` to `KsFloodHiveSystem` | server only |
| How the outbreak is going | `KsFloodOutcomeComponent` on the same entity, `[Access]` to `KsFloodOutcomeSystem` | server only |
| Where a form forages, which nest it guards and from where | `KsFloodAssignmentComponent`, `[Access]` to `KsFloodCoordinationSystem` | server only |
| A nest's posts, quota and alarm | `KsFloodNestComponent`, `[Access]` to `KsFloodCoordinationSystem` | server only |
| A member's copy of the numbers and directive | `KsFloodHiveStatusComponent`, filled by `KsFloodHiveStatusSystem` | the member's own player |
| Membership | `KsFloodFormComponent` | the owner |
| Infector and overseer | `KsFloodInfectorComponent`, `KsFloodOverseerComponent` | the owner |
| Attachment | `KsFloodLatchedComponent`, `KsFloodHostComponent`, owned by `KsFloodLatchSystem` | everyone nearby |
| Growth countdown, spent bodies | `KsFloodGrowthComponent`, `KsFloodSpentComponent` | the Flood and ghosts (`KsFloodHiveInfoSystem`) |
| Overseer views and order markers | visibility layer `VisibilityFlags.KsFlood` | the Flood, scouts and ghosts (`KsFloodVisibilitySystem`) |
| Who is in the pipes, and their route | layer `VisibilityFlags.KsVents`, `KsVentCrawlingComponent`, `KsVentMapComponent` | the crawler; ghosts see the holder |

Hiding these is deliberate: a modified client must not learn what the hive knows. A new hive-only field needs the same treatment, including a re-send when a player becomes someone who may see it (skill `component-state`).

### Prediction

Abilities, latching, view movement, building, the directive and vent travel are predicted, with a popup giving the reason for a refusal. The client only predicts cooldowns for evolving and spawning: it never replaces a player or their mind, and hive-wide checks such as population limits stay on the server. A shared system named `KsShared...` holds the predicted half, and its server subclass does what only the server knows.

### Prototypes, text and art

- `Resources/Prototypes/_KS14/Flood/` is split by the same features, plus `Effects` for its sounds, particles, impact material and spores. Its `Partials` add to upstream prototypes: hostile factions, monkeys' converted form, target queries, and what carpet passes under or never converts. Vent openings are added by `_KS14/VentCrawling/Partials`.
- Text is in `Resources/Locale/{en-US,ru-RU}/_KS14/flood/` and `vent-crawling/`.
- Sprites are in `Resources/Textures/_KS14/Flood/`, sounds in `Resources/Audio/_KS14/Flood/`.
- The on-fire sprites (`onfire.rsi`, `onfire_juggernaut.rsi`) are generated from the body sprites by `Tools/_KS14/generate_flood_fire.py`. Rerun it after changing a body sprite, and add an entry to its `MOBS` for a new mob. The big flames show above the mob's fire stack threshold.

### Feedback

Flood sounds are made with `KsFloodSounds`, or with a `variation` in YAML, so that they vary noticeably in pitch. Forms answer a hit with wet squelches and ichor for blood; shots on forms and structures also raise spores (`KsImpactSurface` material `KsFloodFlesh`). Order cues go only to the overseer and the Flood players around it.

### Upstream edits

All carry `KS14` markers; search for them.

- `GameRules/events.yml` and `dynamic_rules.yml` (the event), `Guidebook/antagonist.yml`.
- `VisibilityFlags`: the two layers.
- `HitscanBasicRaycastSystem`: raises `KsModifyHitscanTargetsEvent`, for what a shot passes through.
- `SharedMeleeWeaponSystem` and the client's `MeleeWeaponSystem`: raise `KsCanWideSwingHitEvent`, for what a wide swing passes over. The client one also calls `KsShoveOrSwing`.
- `FireVisualizerSystem`, `FireVisualsComponent`: a separate state for burning corpses.
- `MeleeSoundSystem`, `SharedGunSystem`, `SharedDoorSystem`: a sound's own pitch variation is kept; impact sounds survive re-prediction.
- `SmokeVisualizerSystem`, `SmokeVisualsComponent`: a cosmetic colour for spore clouds.
- `NPCUtilitySystem`: minimum damage for NPCs picking up melee weapons. `HTNSystem.Klovn.StalePlanning.cs`: drops stale plans, as when an order changes.
- `LoadoutSystem`: hand items are given after hands exist.
- `GibbingSystem`: a gib effect for bodies with `KsGibEffect`.

### Tests

- `Content.IntegrationTests/Tests/_KS14/Flood/`, one file per behaviour.
- `Tests/_KS14/VentCrawling/` and `Tests/_KS14/SpawnPicker/`.

## Why it works this way

- **A dead host takes time to convert, and revival resets it.** Crew get a window to act.
- **One hive-wide evolution stage.** Carpet anywhere and conversions anywhere count toward the same hive, so alerts and evolution follow one value rather than mixing per-station and global figures.
- **A swarm spends one member per conversion or revival**, so merging does not waste infectors.
- **Players keep a body.** A player whose infector is consumed takes over an empty new body. The join sound and greeting play only the first time in a round.
- **Only a normal death ruptures a carrier.** Gibbing or destroying it outright releases nothing, deliberately.
- **The spawn is chosen, not rolled**, so the start is fair on any map without mapping. Security and command areas are kept out by their door access. `KsFloodSpawnSuggestion` markers only raise a place's score. The scout places the overseer under the same rules at shorter range.
- **AI is separate from the abilities.** Coordination is advisory; a player-controlled form decides its own actions.
- **Only idle AI constructors convert walls and windows**, and only ordinary ones at first. Reinforced, plasma, diagonal and directional windows are immune. Reinforced walls are immune until the hive reaches the stage that lets it build its own, read from that build action, so breaching armoured areas is a later threat. A grille under a converted window stays.
- **Flood walls and windows smooth with the station's own**, so a half-converted stretch has no gaps. Reinforced walls join only each other. `Tools/_KS14/generate_flood_walls.py` draws the walls, and makes the window from the membrane.
- **Only players aim badly.** A puppet costs nothing to replace and takes a lot of killing, so a good shot in one beat the crew at their own game. Fire rate and damage are untouched, and AI forms already miss enough.
- **Sacs leave instead of being capped lower.** They look for bodies only nearby and wander only a little, so a nest used to fill to the hive's cap by itself. Spreading them keeps the hive's numbers but lets a nest be assaulted, at the price of small groups turning up elsewhere.
- **Sacs and pods don't count towards the evacuation**, or the AI would call the shuttle by itself.
- **Losing the overseer counts once its deletion has finished**, so a round cleanup never spawns a new hive.
- **Structures are aimed, within a short reach.** Building underfoot shoved the builder off its own wall. Blocking structures are refused where any mob, alive or dead, is, so bodies are not sealed inside. Spore traps lie off the tile grid with a minimum spacing.
- **The autonomous population, each growth's living carriers and trap crowding are capped** to bound both server load and how far a neglected hive can snowball.
