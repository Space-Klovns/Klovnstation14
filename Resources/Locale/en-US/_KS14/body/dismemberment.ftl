ks-body-component-dismembered = [color=#EB4034]{ CAPITALIZE(POSS-ADJ($target)) } {$category} missing![/color]

# categories

ks-body-component-dismemberedcategory-Torso = torso is somehow
ks-body-component-dismemberedcategory-Head = head is
ks-body-component-dismemberedcategory-Ears = ears are
ks-body-component-dismemberedcategory-Eyes = eyes are

ks-body-component-dismemberedcategory-ArmLeft = left arm is
ks-body-component-dismemberedcategory-ArmRight = right arm is
ks-body-component-dismemberedcategory-HandLeft = left hand is
ks-body-component-dismemberedcategory-HandRight = right hand is

ks-body-component-dismemberedcategory-LegLeft = left leg is
ks-body-component-dismemberedcategory-LegRight = right leg is
ks-body-component-dismemberedcategory-FootLeft = left foot is
ks-body-component-dismemberedcategory-FootRight = right foot is

# health examine: how each limb that can be seen is
ks-body-component-limb-present = { CAPITALIZE(SUBJECT($target)) } { CONJUGATE-HAVE($target) } { $part }.
ks-body-component-limb-stand-in = { CAPITALIZE(SUBJECT($target)) } { CONJUGATE-HAVE($target) } { INDEFINITE($organ) } { $organ } for { $part }.

# a limb, with the species it is from, or "none"
ks-body-limb-Head = { $species ->
    [none] a head
   *[other] { INDEFINITE($species) } { $species } head
}
ks-body-limb-Eyes = { $species ->
    [none] eyes
   *[other] { $species } eyes
}
ks-body-limb-Ears = { $species ->
    [none] ears
   *[other] { $species } ears
}
ks-body-limb-ArmLeft = { $species ->
    [none] a left arm
   *[other] { INDEFINITE($species) } { $species } left arm
}
ks-body-limb-ArmRight = { $species ->
    [none] a right arm
   *[other] { INDEFINITE($species) } { $species } right arm
}
ks-body-limb-HandLeft = { $species ->
    [none] a left hand
   *[other] { INDEFINITE($species) } { $species } left hand
}
ks-body-limb-HandRight = { $species ->
    [none] a right hand
   *[other] { INDEFINITE($species) } { $species } right hand
}
ks-body-limb-LegLeft = { $species ->
    [none] a left leg
   *[other] { INDEFINITE($species) } { $species } left leg
}
ks-body-limb-LegRight = { $species ->
    [none] a right leg
   *[other] { INDEFINITE($species) } { $species } right leg
}
ks-body-limb-FootLeft = { $species ->
    [none] a left foot
   *[other] { INDEFINITE($species) } { $species } left foot
}
ks-body-limb-FootRight = { $species ->
    [none] a right foot
   *[other] { INDEFINITE($species) } { $species } right foot
}

# a limb's species, by its markings group
ks-body-species-Arachnid = arachnid
ks-body-species-Diona = diona
ks-body-species-Human = human
ks-body-species-Moth = moth
ks-body-species-Reptilian = reptilian
ks-body-species-Skeleton = skeletal
ks-body-species-Slime = slime
ks-body-species-Vox = vox
ks-body-species-Vulpkanin = vulpkanin
