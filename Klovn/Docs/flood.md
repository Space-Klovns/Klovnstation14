# Flood outbreak

Port of the gameplay design in [Surf Shack 13 PR #404](https://github.com/peppyrmynt/SurfShack13/pull/404), adapted to Klovnstation's entity, action, mind, and NPC systems. The aim is a midround antagonist that spreads through neglected corpses and builds a defendable infestation, rather than instantly turning healthy crew.

## Round flow and counterplay

- The rare high-threat midround event is eligible after 45 minutes with at least 40 players, once per round and not during evacuation. It is available in the basic moderate-antagonist event pool (weight 1) and Dynamic's midround antagonist pool (weight 1, threat budget cost 200, comparable to the zombie outbreak). A ghost-role scout chooses a clear station floor away from crew before establishing the overseer.
- An infector must latch onto a host. Living hosts take bites every two seconds and can shake it off; a dead host must remain attached for twelve seconds. Revival resets the conversion timer. Crew can recover bodies, kill the infector, weld vents and burn growth.
- Humanoid and monkey hosts become combat forms with species-specific tint and size variants; other eligible organic hosts become carriers. The existing mind and implants transfer and equipment is dropped rather than destroyed. Combat forms begin unarmed; armed and rocket variants and juggernauts are admin-spawnable.
- Carriers rupture into infectors; a controlled carrier transfers its mind to an infector. Constructors build biomass, barriers and local spore traps, produce infectors, and can evolve into carriers or the overseer. Only constructors can become the successor overseer.
- The overseer expands the hive, produces constructors and infectors, and directs nearby AI through a separate carpet-bound viewpoint. The body remains vulnerable. Losing the overseer temporarily disrupts movement and the chorus and prevents immediate succession.
- The hive shares an infection count and objective; reanimating a fallen combat form once does not add conversion credit. Ghosts can take over qualifying AI forms, but autonomous infectors are not ghost roles.

## Balance and implementation

- AI populations are capped separately at 30 infectors (counting swarm members) and 30 other forms. Swarms preserve damage when merging; growths have local crowding and offspring limits. Spore traps have a two-trap limit within three tiles.
- Construction uses shared predicted action events and grid anchors; the server retains authoritative infection, population, AI, mind transfer and pipe-network validation. Vent traversal uses a cancellable do-after and revalidates its route on completion. The hive panel and resistance action use the existing action/BUI/buckle systems.
- Carpet slows non-Flood and heals standing Flood. Growth warns ten seconds before its carrier spawn and uses SS14 ammonia/nitrous oxide in place of the source's miasma/BZ. These equivalents are a balance adaptation, not identical gas chemistry.
- English and Russian localisation, guidebook pages and asset attribution metadata accompany the feature. All feature-specific implementation is under `_KS14`; the existing NPC utility and event/guide registries have small integration additions. No private module or engine pointer changes are required.

## AI coordination

Autonomous combat forms, carriers and juggernauts pool visible enemy sightings within eight tiles every two seconds. They favour the enemy that the most local fighters can engage, while the normal gun/melee utility queries still enforce faction, accessibility and weapon requirements. Idle combat forms and juggernauts take up to four distinct two-tile-radius guard posts near a living overseer or nest. Combat, direct overseer orders and grenade retreat take precedence. Infectors reserve separate reachable, visible corpses and prefer humanoid hosts; a deleted, revived, contained or already-latched corpse cannot be claimed by a second infector. Reservations are advisory to AI; player-controlled forms remain authoritative over their own actions.

## Progression and crew alerts

The hive panel shows total living population, AI caps, growths, cumulative infection count, infested floor tiles, and its evolution stage. Stage 1 requires 20 carpet tiles or 2 infections, stage 2 requires 60 tiles or 5 infections, and stage 3 requires 150 tiles or 12 infections. Progression remains unlocked for the round. A station with infestation receives one escalating biohazard announcement per reached stage.

Ordinary combat forms can still become constructors or carriers. At stage 1, a combat form standing on carpet can instead become a fast, fragile stalker (100 health, 6 movement speed); at stage 2 it can become a slower vanguard (240 health, 3 movement speed) with the abomination sprite. Both retain standard hands and weapon use. The juggernaut remains admin-only.

Combat AI seeks weapon upgrades in categorical order: loaded guns, grenades, melee dealing more than 15 effective damage, then natural attacks. It approaches enemies at throwing distance, uses the Field Commander grenade subsystem and retreats from the blast. Idle combat units sometimes break ordinary windows. Idle autonomous constructors convert ordinary station walls into Flood walls after 15 seconds of uninterrupted work; reinforced walls are immune. Flood have intrinsic door prying, using standard door restrictions and do-afters rather than bypassing welded or bolted doors.

The overseer view uses a non-colliding movement body and follows connected carpet, with no corner jumps across disconnected tiles. Growths are drawn above carpet. The Flood UI uses the original Surf Shack olive and yellow theme tokens in Klovn's tgui style.

## Verification before merge

Run the Flood tests in `Content.IntegrationTests/Tests/_KS14/Flood/` with the repository's supported .NET SDK, and run the normal prototype, localisation and integration checks. In a local client/server session, exercise scout placement, corpse conversion and interruption, vent travel, AI weapon selection, hive construction, overseer succession and simultaneous actions with a lagged client. Check sprites, sounds and role presentation in-game. Static validation has been performed on the fork. The upstream PR now runs CI; full integration tests and multiplayer playtesting are outstanding.
