ks-crew-vehicle-interior-no-build = You can't build inside a vehicle.

ks-crew-vehicle-verb-enter = Get in
ks-crew-vehicle-verb-exit = Get out
ks-crew-vehicle-enter-use-a-door = Get in through one of its doors.
ks-crew-vehicle-enter-full = { CAPITALIZE(THE($vehicle)) } is full.
ks-crew-vehicle-enter-failed = You can't get in.
ks-crew-vehicle-buckled = Unbuckle first.
ks-crew-vehicle-exit-blocked = Something outside is in the way.
ks-crew-vehicle-exit-moving = It's moving too fast to get out.
ks-crew-vehicle-exit-no-floor = There's no floor to step out onto.

ks-crew-vehicle-run-over = { CAPITALIZE(THE($vehicle)) } runs { THE($victim) } over!
ks-crew-vehicle-crash-lockout = The crash has stalled the engine!

ks-crew-vehicle-alert-ammo-name = Rounds
ks-crew-vehicle-alert-ammo-desc = Rounds left in the weapon you have selected.
ks-crew-vehicle-select-weapon-examine = Fires { THE($weapon) }: { $rounds } rounds left.

ks-crew-vehicle-ammo-port-examine = The weapon it loads has [color=yellow]{ $count }[/color] of { $capacity } rounds.
ks-crew-vehicle-ammo-port-loaded = Loaded { $count } { $count ->
    [one] round
   *[other] rounds
}.
ks-crew-vehicle-ammo-port-full = The weapon is full.
ks-crew-vehicle-ammo-port-wrong-ammo = That doesn't fit this weapon.
ks-crew-vehicle-ammo-port-no-weapon = There is no weapon to load.
ks-crew-vehicle-ammo-port-chambered = Chambered: [color=yellow]{ $round }[/color].
ks-crew-vehicle-ammo-port-verb-unload = Unload
ks-crew-vehicle-ammo-port-unloaded = You take { THE($round) } out.
ks-crew-vehicle-ammo-port-empty = There is nothing loaded.

ks-crew-vehicle-ride-verb-climb-down = Climb down
ks-crew-vehicle-ride-full = There's no room left on { THE($vehicle) }.
ks-crew-vehicle-ride-nowhere-to-climb-down = There's nowhere clear to climb down to.
ks-crew-vehicle-ride-climb-down-first = Climb down first.

ks-crew-vehicle-intercom-verb = { $enabled ->
    [true] Turn the intercom off
   *[false] Turn the intercom on
}
ks-crew-vehicle-intercom-examine = The intercom is [color=yellow]{ $enabled ->
    [true] on
   *[false] off
}[/color].
ks-crew-vehicle-intercom-switched = { $enabled ->
    [true] You turn the intercom on.
   *[false] You turn the intercom off.
}
ks-crew-vehicle-intercom-none = This vehicle has no intercom.
