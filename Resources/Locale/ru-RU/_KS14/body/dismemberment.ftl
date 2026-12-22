# KS14: automatically translated; see _KS14/Localization/translation-review.tsv.

ks-body-component-dismembered = { "[" }color=#EB4034{ "]" }{ CAPITALIZE(POSS-ADJ($target)) } { $category } Отсутствует!{ "[" }/color{ "]" }
ks-body-component-dismemberedcategory-ArmLeft = левая рука — это
ks-body-component-dismemberedcategory-ArmRight = правая рука — это
ks-body-component-dismemberedcategory-Ears = уши — это
ks-body-component-dismemberedcategory-Eyes = глаза — это
ks-body-component-dismemberedcategory-FootLeft = левая нога — это
ks-body-component-dismemberedcategory-FootRight = правая нога — это
ks-body-component-dismemberedcategory-HandLeft = левая рука — это
ks-body-component-dismemberedcategory-HandRight = правая рука — это
ks-body-component-dismemberedcategory-Head = глава — это
ks-body-component-dismemberedcategory-LegLeft = левая нога — это
ks-body-component-dismemberedcategory-LegRight = правая нога — это
ks-body-component-dismemberedcategory-Torso = туловище как-то

# health examine: how each limb that can be seen is
ks-body-component-limb-present = У { GENDER($target) ->
    [female] неё
    [epicene] них
   *[other] него
} { $part }.
ks-body-component-limb-stand-in = У { GENDER($target) ->
    [female] неё
    [epicene] них
   *[other] него
} { $organ } вместо { $part }.

# a limb, with the species it is from, or "none"
ks-body-limb-Head = { $species ->
    [none] голова
   *[other] голова { $species }
}
ks-body-limb-Eyes = { $species ->
    [none] глаза
   *[other] глаза { $species }
}
ks-body-limb-Ears = { $species ->
    [none] уши
   *[other] уши { $species }
}
ks-body-limb-ArmLeft = { $species ->
    [none] левая рука
   *[other] левая рука { $species }
}
ks-body-limb-ArmRight = { $species ->
    [none] правая рука
   *[other] правая рука { $species }
}
ks-body-limb-HandLeft = { $species ->
    [none] левая кисть
   *[other] левая кисть { $species }
}
ks-body-limb-HandRight = { $species ->
    [none] правая кисть
   *[other] правая кисть { $species }
}
ks-body-limb-LegLeft = { $species ->
    [none] левая нога
   *[other] левая нога { $species }
}
ks-body-limb-LegRight = { $species ->
    [none] правая нога
   *[other] правая нога { $species }
}
ks-body-limb-FootLeft = { $species ->
    [none] левая ступня
   *[other] левая ступня { $species }
}
ks-body-limb-FootRight = { $species ->
    [none] правая ступня
   *[other] правая ступня { $species }
}

# a limb's species, by its markings group
ks-body-species-Arachnid = арахнида
ks-body-species-Diona = дионы
ks-body-species-Human = человека
ks-body-species-Moth = ниана
ks-body-species-Reptilian = унатха
ks-body-species-Skeleton = скелета
ks-body-species-Slime = слаймолюда
ks-body-species-Vox = вокса
ks-body-species-Vulpkanin = вульпканина
