ks-raid-admin-no-rule = No extraction round is running.
ks-raid-admin-no-raid = There is no raid map right now.

ks-raid-regenerate-command-desc = Purges the current raid at once and opens a fresh one in its place, without ending the round, whichever raid of the list this is.
ks-raid-regenerate-command-help = Usage: ks_raid_regenerate [theme] [seed]. The theme is a raid theme id, or - for one of the raid's own at random. The seed makes the same map again when given the same theme; a new random one when left out. Whoever is on the raid map is killed and sent back, as at the end of a raid.
ks-raid-regenerate-command-bad-theme = '{ $theme }' is not a raid theme.
ks-raid-regenerate-command-bad-seed = '{ $seed }' is not a whole number.
ks-raid-regenerate-command-refused = The round is already ending, there is nothing to regenerate.
ks-raid-regenerate-command-done = Purged, and generating raid { $raid } again from seed { $seed }.
ks-raid-regenerate-command-completion-theme = [theme id, or - for random]
ks-raid-regenerate-command-completion-seed = [seed, a whole number]

ks-raid-time-command-desc = Sets the time remaining in the open raid.
ks-raid-time-command-help = Usage: ks_raid_time <seconds>. The raid ends, and its purge begins, that long from now. 0 ends it at once. Warnings still ahead of the new time are given again. Only while a raid is open.
ks-raid-time-command-bad-seconds = '{ $seconds }' is not a number of seconds from 0 to a month.
ks-raid-time-command-not-active = No raid is open: it can't be timed in this phase.
ks-raid-time-command-done = The raid now ends in { $seconds } s.
ks-raid-time-command-completion = <seconds>

ks-raid-power-command-desc = Switches the raid facility's power on or off, as at its generator.
ks-raid-power-command-help = Usage: ks_raid_power <on|off>. A player can switch the generator back. Switching on does not repair a cut cable or a destroyed plant.
ks-raid-power-command-no-plant = This raid map has no generator left to switch.
ks-raid-power-command-done = { $on ->
    [true] Raid power switched on.
   *[false] Raid power switched off.
}
ks-raid-power-command-completion = <on|off>

ks-raid-response-command-desc = Sends the site's response force into the open raid now, whatever its triggers.
ks-raid-response-command-help = Usage: ks_raid_response. As a trigger would, but whatever the time left: after the rule's delay the power is cut (unless already down) and the rifts open, then the squads come through and make for the centre. Once a raid.
ks-raid-response-command-not-active = No raid is open: there is nothing to send the response into.
ks-raid-response-command-refused = This raid has no response, or it was already sent or called off.
ks-raid-response-command-done = The response is on its way.

ks-raid-override-command-desc = Runs, stops or reports the Redacted's early purge at the core console.
ks-raid-override-command-help = Usage: ks_raid_override <start|stop|status>. start: cut the raid's time left to the override's countdown now, with no wind-up; the crew's death does not stop it, only a contractor at the console, the power or stop does. stop: lift a winding-up or running override and put the end time back as it was (never earlier than the current end, so a ks_raid_time set meanwhile is kept). status: the stage, the wind-up left, the crew, the time left as it was and as it is. -1 means none.
ks-raid-override-command-none = This raid has no override.
ks-raid-override-command-start-refused = It cannot run: it is already running, there is no console, or too little time is left.
ks-raid-override-command-start-done = The override runs.
ks-raid-override-command-stop-refused = No override is winding up or running.
ks-raid-override-command-stop-done = The override is lifted.
ks-raid-override-command-status = Override: { $stage }. Wind-up left { $windup } s, crew { $crew }, console { $console }. Time left before it { $original } s, now { $remaining } s.
ks-raid-override-command-completion = <start|stop|status>

ks-raid-state-command-desc = Prints the current raid: its place in the round, phase, theme, seed, time left, rooms, NPCs and power.
ks-raid-state-command-help = Usage: ks_raid_state. The seed is the one that made this very map: give it to ks_raid_regenerate with the theme to make it again.
ks-raid-state-command-phase = Raid { $raid } of { $total }, phase: { $phase ->
    [intermission] intermission
    [generating] generating
    [active] active
    [collapsing] collapsing
   *[finished] finished
}
ks-raid-state-command-time = Time left: { $seconds } s
ks-raid-state-command-no-raid = There is no raid map right now.
ks-raid-state-command-theme = Theme: { $theme }, seed: { $seed } (attempt { $attempts })
ks-raid-state-command-zone = Zone { $zone }: { $rooms } rooms
ks-raid-state-command-npcs = NPCs: { $count }
ks-raid-state-command-npc-kind = { "  " }{ $kind }: { $count }
ks-raid-state-command-power = Power: { $power ->
    [on] on
    [off] off
   *[none] none, the theme has no plant
}

ks-raid-tp-command-desc = Teleports your body to a place in the open raid.
ks-raid-tp-command-help = Usage: ks_raid_tp <insertion|connector|plant|beacon> [index]. Insertions and connectors are numbered from 0 in the order the map lists them (0 when left out). The plant is the generator in the core; the beacon is the extraction beacon nearest you.
ks-raid-tp-command-bad-index = '{ $index }' is not a whole number.
ks-raid-tp-command-no-body = You have no body to move.
ks-raid-tp-command-no-destination = This raid has no { $target } number { $index }.
ks-raid-tp-command-stuck = You can't be moved just now: you are buckled to something that won't let go.
ks-raid-tp-command-done = Teleported: { $target }.
ks-raid-tp-command-completion-target = <insertion|connector|plant|beacon>
ks-raid-tp-command-completion-index = [index from 0]
