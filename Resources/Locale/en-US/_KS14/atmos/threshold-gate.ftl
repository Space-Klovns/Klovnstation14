ks-threshold-gate-examined-status = It is [color={ $enabled ->
    [true] green]on
   *[false] red]off
}[/color].
ks-threshold-gate-examined-tolerance = It lets gas through while its input is { $inverted ->
    [true] more than
   *[false] within
} [color=lightblue]{ $tolerance } K[/color] { $inverted ->
    [true] away from
   *[false] of
} [color=lightblue]{ $temperature } K[/color].
ks-threshold-gate-examined-range = It lets gas through while its input is { $inverted ->
    [true] outside
   *[false] between
} [color=lightblue]{ $minimum } K[/color] and [color=lightblue]{ $maximum } K[/color].
ks-threshold-gate-examined-pressure = It lets gas through while its input pressure is { $inverted ->
    [true] below
   *[false] at or above
} [color=lightblue]{ $pressure } kPa[/color].

ks-threshold-gate-verb-on = Turn on
ks-threshold-gate-verb-off = Turn off

ks-threshold-gate-unanchor-on = Turn it off first!

ks-threshold-gate-ui-title = Threshold Gate
ks-threshold-gate-ui-set = Set
ks-threshold-gate-ui-max = Max
ks-threshold-gate-ui-target = Target (K):
ks-threshold-gate-ui-tolerance = Tolerance (K):
ks-threshold-gate-ui-minimum = Minimum (K):
ks-threshold-gate-ui-maximum = Maximum (K):
ks-threshold-gate-ui-pressure = Pressure (kPa):
ks-threshold-gate-ui-mode-label = Mode:
ks-threshold-gate-ui-mode-tolerance = Tolerance
ks-threshold-gate-ui-mode-range = Min-max
ks-threshold-gate-ui-criteria-label = Gate on:
ks-threshold-gate-ui-criteria-temperature = Temperature
ks-threshold-gate-ui-criteria-pressure = Pressure
ks-threshold-gate-ui-criteria-both = Both
ks-threshold-gate-ui-temperature-heading = Temperature
ks-threshold-gate-ui-pressure-heading = Pressure
ks-threshold-gate-ui-temperature-inverted = Open outside these limits
ks-threshold-gate-ui-pressure-inverted = Open below this pressure
ks-threshold-gate-ui-operation-heading = Operation
ks-threshold-gate-ui-pressure-inverted-off = Open at or above this pressure
ks-threshold-gate-ui-not-used = Not used in this mode
ks-threshold-gate-ui-temperature-inverted-off = Open within these limits
ks-threshold-gate-ui-max-tooltip = Set the maximum to the highest temperature the gate can take, so only the minimum limits.
