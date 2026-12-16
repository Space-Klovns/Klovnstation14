ks-power-switch-on = { CAPITALIZE(THE($machine)) } switches on.
ks-power-switch-off = { CAPITALIZE(THE($machine)) } switches off.
ks-power-switch-examine = It is switched [color={ $on ->
    [true] lime]on
   *[false] red]off
}[/color].
