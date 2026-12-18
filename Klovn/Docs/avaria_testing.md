# Avaria manual test checklist

These are **manual tests still to be performed**. Automated integration tests do not replace an in-game pass. Record the build, map, player count, result, and any relevant logs for each run. Keep failed items unchecked and link their issue or notes.

## Setup

- [ ] Start the `avaria` preset on the space-based Saltern placeholder or a disposable test map. The preset is hidden from the normal vote while unfinished.
- [ ] Manually map spawn points for `KsAvariaCrew` and `KsAvariaSecurity`; the placeholder keeps Saltern's original spawn markers.
- [ ] Provide power and access to a sealed, initially breathable 3x3 room. Place Avaria equipment using mapping or the administrator spawn menu; Saltern is not modified automatically.
- [ ] Place a security chip dispenser (`KsComputerSecurityChipDispenser`), an Avaria autolathe (`KsAvariaAutolathe`) and an Avaria security techfab (`KsAvariaSecurityTechFab`), an Avaria research server (`KsAvariaResearchServer`), and a research catalogue computer (`KsComputerResearchCatalogue`). Connect the lathes and catalogue to the server.
- [ ] Place a life support unit (`KsAvariaLifeSupportMachine`), life support conduits (`KsAvariaLifeSupportPipe`), and a vent (`KsAvariaLifeSupportVent`) on anchored adjacent tiles. Run a conduit into the test room. Provide filled and empty Avaria normal and emergency oxygen tanks.

## Security dispenser and access chips

- [ ] Security access opens the dispenser; an ID without security access cannot open it.
- [ ] The starting balance is 10 security credits. A security fabrication chip costs 5; two purchases succeed and a third is rejected.
- [ ] Each purchase gives the buyer a usable chip. Verify the chip's Russian name and description with the client set to Russian.
- [ ] Without a chip, neither fabricator offers the Mk58 chip recipe. Insert the chip into either slot: that lathe offers the Mk58 and pistol magazines, and the other lathe does not gain them.
- [ ] Eject the chip using the context menu: the chip recipes disappear from that lathe. Move it to the other lathe and confirm the recipes follow it.
- [ ] Verify ordinary lathe recipes still work and the chip is returned when the machine is dismantled or broken. Check behavior when a chip is removed after an item was queued.

## Research catalogue

- [ ] The seeded Avaria server starts with 25,000 research points. Connect the catalogue and a compatible lathe to it.
- [ ] Purchase an affordable, available technology. The displayed balance decreases once and its compatible recipes appear on the connected lathe.
- [ ] An unaffordable, already purchased, or prerequisite-locked technology cannot be bought. Try simultaneous purchases from two clients.
- [ ] Select another server and back again; research and balances remain specific to each server. A lathe connected after a purchase receives the existing unlocks.
- [ ] Inspect both English and Russian names, descriptions, labels, and prices. Confirm the catalogue fits in its window and remains responsive under latency.

## Breathing and oxygen tanks

- [ ] At round start and on late join, breathing crew receive the Avaria consumption rate; test an ordinary non-Avaria round as a control.
- [ ] In a sealed 3x3 room at normal pressure and temperature with no working life support, have one human breathe for one minute. Watch oxygen, CO₂, and suffocation with an analyzer and medical readout. First suffocation should occur roughly 50–70 seconds after starting; record actual time and whether it persists.
- [ ] Repeat with a connected, powered life-support vent. The person should remain breathable for at least 75 seconds and the CO₂ should not steadily accumulate.
- [ ] Connect a filled Avaria normal tank and measure its useful duration: approximately 4½ minutes. Repeat with the emergency tank: approximately one minute. Confirm they use the normal and emergency tank sprites and slots respectively.
- [ ] Compare the tank and room breathing rates at the same oxygen partial pressure. Test with internals toggled off, an empty tank, and a disconnected or removed breath mask.
- [ ] Test a Vox and a slime person with suitable nitrogen supplies. Their larger breaths should produce their normal nitrogen waste gases. The current life-support unit fills oxygen, not nitrogen; verify nitrogen supplies separately.

## Life support and conduits

- [ ] A powered unit supplies oxygen toward normal partial pressure and scrubs CO₂ and the standard scrubber contaminants at every connected vent.
- [ ] A vent disconnected by removing or unwrenching its conduit stops receiving oxygen and stops scrubbing; reconnect it and verify recovery. Test a branch with multiple vents.
- [ ] Remove power and confirm both vent processing and tank filling stop; restore power and check they resume. Check pressure does not exceed the unit's limit.
- [ ] Insert an empty Avaria normal tank and time a full oxygen refill: approximately 30 seconds. Repeat for the emergency tank and a partially filled tank. Eject it and verify its pressure and usability with internals.
- [ ] Try a gas analyzer on the unit, conduit, and vent: no crash and no fictitious gas-pipe contents. Confirm ordinary atmospheric pipes do not join the life-support network.
- [ ] Wrench, move, replace, and dismantle the components; verify the inserted tank is not lost and pipe changes update the right vents. Inspect their appearance under plating and floor tiles.

## New mode features

### Placeholder map and crew

- [ ] Select the hauler crew and security roles in the character editor. Start a round with both and verify that each spawns at an appropriate Saltern spawn point with their ID, headset, clothes, and backpack.
- [ ] Verify crew can access the operating departments but not the armory; security can use the armory and the security chip dispenser. Security starts without a firearm.
- [ ] Late join both roles, and verify normal Saltern and other game modes still use their original jobs and map.
- [ ] Confirm the placeholder station is surrounded by space rather than Saltern's usual planet. Its layout and equipment placement are temporary.

### Avaria fabricators

- [ ] Spawn `KsAvariaAutolathe` and `KsAvariaSecurityTechFab`, power them, and confirm their short placeholder recipe lists contain no firearms or ammunition by default.
- [ ] Insert a security fabrication chip into each machine in turn. Its authorized recipes appear only in the machine holding the chip and disappear when it is ejected.
- [ ] Dismantle both machines with chips inserted: the chips and the respective Avaria circuit boards are returned. Rebuild them and confirm the same curated machines are constructed.
- [ ] Verify ordinary autolathes and security techfabs still retain their original recipes.

### Equipment malfunctions

- [ ] In an Avaria round with working station machinery, wait for the randomized malfunction timer. Confirm an attention sound and a diagnostic announcement accompany either a small chemical fire or a severed MV/HV power cable.
- [ ] With clients set to English and Russian, confirm each sees the malfunction announcement in their selected language.
- [ ] Locate a wiring fault and confirm an MV or HV power cable was severed; repair it with the matching cable coil and verify power-network connectivity recovers. Confirm LV/APC cables, uncuttable cables, and machinery-panel wires are unaffected.
- [ ] Repeat with an energized MV or HV cable and check the normal arc-flash behavior occurs. Repeat without power and check no live arc is produced.
- [ ] Locate and extinguish a chemical fire, and confirm ordinary fire and atmosphere interactions apply. Repeat with no valid target and verify the round does not error or affect non-station grids.
- [ ] Confirm malfunctions repeat at randomized intervals in Avaria and do not enter the normal station event pool in other modes.

### Asteroid destruction front

- [ ] Start Avaria repeatedly and confirm either the asteroid or ADS threat is selected. The crew should receive its warning after about five minutes and the disaster should start after about fifteen minutes.
- [ ] Try all four impact directions and confirm the warning names the side from which destruction begins. The rock edge should be jagged and advance in periodic bursts.
- [ ] Confirm floor, walls, and anchored machinery disappear progressively from the impact side, including after the station splits into separate grids. The far side should remain intact until the front reaches it.
- [ ] Put a living person in a locker or other container in the front's path. They should be released into the resulting space rather than deleted with the container. Check that the front disappears when its rule ends.
- [ ] When the asteroid evacuation shuttle arrives, confirm it is in space beyond the side opposite the incoming front and requires a spacewalk. Repeat with a rotated or fragmented station and check it does not overlap another grid.
- [ ] Call the emergency shuttle before the disaster warning and confirm it still arrives in space at the destination appropriate to the already-selected threat.
- [ ] Confirm the asteroid rule automatically calls the shuttle during the destruction phase, with the configured travel time, and that the shuttle cannot be recalled.

### ADS battery and communications relays

- [ ] Before an ADS round, manually place powered `KsAvariaRelayComputer` entities on the station. Confirm they display a requested item and shared progress when the warning arrives.
- [ ] Install the requested items at different relays and confirm progress updates at each one. Try an incorrect item and an unpowered relay; neither should accept it.
- [ ] Destroy a relay and confirm the remaining required item count increases. Establish the uplink using the survivors and confirm the battery stands down and the round ends with crew success.
- [ ] In a separate round, destroy the last relay. Confirm the evacuation announcement and a five-minute shuttle call. The shuttle should arrive nearby in space and require a spacewalk.
- [ ] Allow the battery to fire. Confirm an announcement precedes each strike by ten seconds, impacts occur near living crew, and floor and structures are destroyed while people and occupants of destroyed containers are not gibbed.

### Avaria traitor

- [ ] Enable the Avaria traitor preference and start an Avaria round with enough players. Confirm the selected traitor keeps their crew job and receives the traitor briefing and a working PDA uplink code (or an implant if no suitable PDA exists).
- [ ] Open the uplink and confirm the Avaria placeholder catalogue and starting currency are present. Verify ordinary traitor uplinks retain their normal catalogue.
- [ ] Check that the traitor receives the objective to prevent the crew objective. Verify it succeeds when the crew fails and fails when the ADS uplink succeeds or a living non-antagonist escapes aboard the emergency shuttle.

Add manual checks here as each requested disaster, malfunction, objective, role, shuttle, or fabrication feature is implemented. Do not mark an unimplemented feature as tested.
