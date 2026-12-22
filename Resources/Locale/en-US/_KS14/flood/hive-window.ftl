ks-flood-directive = Hive directive
ks-flood-submit = Update
ks-flood-help-overseer = Stand on carpet to scout. Direct the hive targets a crew member or rallies nearby units at a floor tile. Your body can still be attacked.
ks-flood-help-constructor = Grow carpet underfoot and shape the nest. You can become a carrier or replace a fallen overseer once the chorus returns.
ks-flood-help-carrier = Approach a target and release your swarm. You will take control of an infector.
ks-flood-help-infector = Attack to latch on. Only a corpse can be converted. Use Reanimate on fallen combat forms or use a vent’s context menu to travel.
ks-flood-help-combat = Pick up station weapons, guard infectors and evolve when the hive needs a builder or carrier.
ks-flood-help-juggernaut = Break through defended passages and shield the swarm.
ks-flood-help-stalker = Use your speed to flank isolated crew. You are fragile, so retreat onto carpet to heal.
ks-flood-help-vanguard = Hold chokepoints and shield infectors. Your heavy body is slow, so let faster forms pursue fleeing crew.
ks-flood-stage-remaining = Reach stage { $stage } by covering { $tiles } more { $tiles ->
    [one] tile
   *[other] tiles
} or infecting { $hosts } more { $hosts ->
    [one] host
   *[other] hosts
}.
ks-flood-stage-complete = The hive has reached its final stage.
ks-flood-progress = Hosts infected: { $infected } · Infested floor tiles: { $biomass } · Hive stage: { $stage }
ks-flood-census = Living units { $living } · Growths { $growing } · AI forms { $units }/{ $cap } · AI infectors { $infectors }/{ $cap }
ks-flood-evolution-tree = Combat → Constructor / Carrier / Stalker ({ $stalker ->
    [true] unlocked
   *[false] locked
}) / Vanguard ({ $vanguard ->
    [true] unlocked
   *[false] locked
}). Constructor → Overseer / Carrier. Advanced evolutions require carpet.
