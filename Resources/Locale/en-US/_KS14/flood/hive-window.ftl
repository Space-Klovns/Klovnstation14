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
ks-flood-census = Living units { $living } · Growths { $growing } · AI forms { $units }/{ $cap } · AI sacs { $infectors }/{ $cap }
ks-flood-evolution-row = { $source } → { $targets }.
ks-flood-evolution-target = { $name }{ $gate ->
    [locked] { " " }(locked)
    [unlocked] { " " }(unlocked)
   *[none] { "" }
}{ $carpet ->
    [true] { " " }[on carpet]
   *[false] { "" }
}
ks-flood-form-kind-combat = Lurching puppet
ks-flood-form-kind-infector = Skittering sac
ks-flood-form-kind-carrier = Bloated bladder
ks-flood-form-kind-constructor = Flesh shaper
ks-flood-form-kind-overseer = Rooted mind
ks-flood-form-kind-juggernaut = Corpse colossus
