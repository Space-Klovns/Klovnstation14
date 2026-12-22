ks-flood-directive = Hive directive
ks-flood-submit = Update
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
