ks-dismember-verb-category = Расчленить
ks-dismember-verb-text = { CAPITALIZE($part) }
ks-dismember-verb-message = Рубить, пока не отвалится.
ks-dismember-verb-message-incapacitated = Сначала жертва должна быть не в состоянии сопротивляться.

ks-dismember-start = { CAPITALIZE(THE($user)) } начинает отрубать { $part }! Жертва: { THE($victim) }.
ks-dismember-start-self = { CAPITALIZE(THE($user)) } начинает отрубать себе { $part }!
ks-dismember-finish = { CAPITALIZE(THE($user)) } отрубает { $part }! Жертва: { THE($victim) }.
ks-dismember-finish-self = { CAPITALIZE(THE($user)) } отрубает себе { $part }!

# the parts, by case
ks-dismember-part-head = { $case ->
    [accusative] голову
   *[nominative] голова
}
ks-dismember-part-arm-left = { $case ->
    [accusative] левую руку
   *[nominative] левая рука
}
ks-dismember-part-arm-right = { $case ->
    [accusative] правую руку
   *[nominative] правая рука
}
ks-dismember-part-hand-left = { $case ->
    [accusative] левую кисть
   *[nominative] левая кисть
}
ks-dismember-part-hand-right = { $case ->
    [accusative] правую кисть
   *[nominative] правая кисть
}
ks-dismember-part-leg-left = { $case ->
    [accusative] левую ногу
   *[nominative] левая нога
}
ks-dismember-part-leg-right = { $case ->
    [accusative] правую ногу
   *[nominative] правая нога
}
ks-dismember-part-foot-left = { $case ->
    [accusative] левую ступню
   *[nominative] левая ступня
}
ks-dismember-part-foot-right = { $case ->
    [accusative] правую ступню
   *[nominative] правая ступня
}
