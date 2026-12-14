ks-threshold-gate-examined-status = It is [color={ $enabled ->
    [true] green]on
   *[false] red]off
}[/color].
ks-threshold-gate-examined-tolerance = It lets gas and liquid through while its input is { $inverted ->
    [true] more than
   *[false] within
} [color=lightblue]{ NATURALFIXED($tolerance, 1) } K[/color] { $inverted ->
    [true] away from
   *[false] of
} [color=lightblue]{ NATURALFIXED($temperature, 1) } K[/color].
ks-threshold-gate-examined-range = It lets gas and liquid through while its input is { $inverted ->
    [true] outside
   *[false] between
} [color=lightblue]{ NATURALFIXED($minimum, 1) } K[/color] and [color=lightblue]{ NATURALFIXED($maximum, 1) } K[/color].
ks-threshold-gate-examined-pressure = It lets gas and liquid through while its input pressure is { $inverted ->
    [true] below
   *[false] at or above
} [color=lightblue]{ NATURALFIXED($pressure, 1) } kPa[/color].

ks-threshold-gate-verb-on = Turn on
ks-threshold-gate-verb-off = Turn off

ks-threshold-gate-unanchor-on = Turn it off first!

ks-threshold-gate-ui-on = On
ks-threshold-gate-ui-off = Off
ks-threshold-gate-ui-status-heading = Status
ks-threshold-gate-ui-inlet-temperature = Inlet temperature
ks-threshold-gate-ui-inlet-pressure = Inlet pressure
ks-threshold-gate-ui-value-kelvin = { NATURALFIXED($value, 1) } K
ks-threshold-gate-ui-value-kilopascal = { NATURALFIXED($value, 1) } kPa
ks-threshold-gate-ui-flow = Gate
ks-threshold-gate-ui-flowing = Flowing
ks-threshold-gate-ui-closed = Closed
ks-threshold-gate-ui-operation-heading = Operation
ks-threshold-gate-ui-criteria-label = Gate on
ks-threshold-gate-ui-criteria-temperature = Temperature
ks-threshold-gate-ui-criteria-pressure = Pressure
ks-threshold-gate-ui-criteria-both = Both
ks-threshold-gate-ui-not-used = Not used in this mode
ks-threshold-gate-ui-temperature-heading = Temperature
ks-threshold-gate-ui-mode-label = Mode
ks-threshold-gate-ui-mode-tolerance = Tolerance
ks-threshold-gate-ui-mode-range = Min-max
ks-threshold-gate-ui-target = Target
ks-threshold-gate-ui-tolerance = Tolerance
ks-threshold-gate-ui-minimum = Minimum
ks-threshold-gate-ui-maximum = Maximum
ks-threshold-gate-ui-temperature-inverted-off = Open within these limits
ks-threshold-gate-ui-temperature-inverted = Open outside these limits
ks-threshold-gate-ui-pressure-heading = Pressure
ks-threshold-gate-ui-pressure = Pressure
ks-threshold-gate-ui-pressure-inverted-off = Open at or above this pressure
ks-threshold-gate-ui-pressure-inverted = Open below this pressure
ks-threshold-gate-ui-unit-kelvin = K
ks-threshold-gate-ui-unit-kilopascal = kPa
