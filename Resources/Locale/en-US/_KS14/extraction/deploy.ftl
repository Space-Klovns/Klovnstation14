ks-extraction-pad-closed = The pad stays dark. { $state ->
    [waiting] The next raid opens in { $minutes } { $minutes ->
        [one] minute
       *[other] minutes
    }.
    [preparing] The next raid is still being charted.
    [closing] The raid is closing.
   *[other] No more raids today.
}
ks-extraction-pad-charging = The pad hums as { THE($user) } steps onto it.
ks-extraction-pad-open = The pad lights up: a raid is open.
ks-extraction-pad-closing = The pad flickers: the raid is closing. Whoever is still inside won't make it back.
ks-extraction-pad-cycling = The pad goes dark as the raid is cleared away.
ks-extraction-pad-examine = { $state ->
    [open] It glows steadily. The raid closes in { $minutes } { $minutes ->
        [one] minute
       *[other] minutes
    }.
    [waiting] It is dark. The next raid opens in { $minutes } { $minutes ->
        [one] minute
       *[other] minutes
    }.
    [preparing] It is dark. The next raid is still being charted.
    [closing] It flickers. The raid is closing.
   *[other] It is dark. No more raids today.
}
ks-extraction-beacon-dead = The beacon is dead. The raid it led to is over.
ks-extraction-beacon-charging = The beacon locks on to { THE($user) }.
ks-extraction-beacon-examine = { $live ->
    [true] It pulses, ready to pull you home.
   *[false] It is dead.
}
ks-extraction-lift-no-power = LIFT OFFLINE - NO POWER IN THIS SECTOR
ks-extraction-lift-power-restored = The lift's motor spins up. Power restored.
ks-extraction-lift-power-lost = The lift's motor dies. No power.
