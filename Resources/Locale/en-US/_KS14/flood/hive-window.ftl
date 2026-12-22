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
ks-flood-evolution-row = { $source } → { $targets }.
ks-flood-evolution-target = { $name }{ $gate ->
    [locked] { " " }(locked)
    [unlocked] { " " }(unlocked)
   *[none] { "" }
}{ $carpet ->
    [true] { " " }[on carpet]
   *[false] { "" }
}
ks-flood-form-kind-combat = Combat
ks-flood-form-kind-infector = Infector
ks-flood-form-kind-carrier = Carrier
ks-flood-form-kind-constructor = Constructor
ks-flood-form-kind-overseer = Overseer
ks-flood-form-kind-juggernaut = Juggernaut
