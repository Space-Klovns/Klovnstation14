ks-crew-vehicle-interior-no-build = Внутри машины строить нельзя.

ks-crew-vehicle-verb-enter = Сесть
ks-crew-vehicle-verb-exit = Выйти
ks-crew-vehicle-enter-use-a-door = Садиться нужно через одну из дверей.
ks-crew-vehicle-enter-full = Свободных мест нет.
ks-crew-vehicle-enter-failed = Сесть не получается.
ks-crew-vehicle-buckled = Сначала отстегнитесь.
ks-crew-vehicle-exit-blocked = Снаружи что-то мешает.
ks-crew-vehicle-exit-moving = Слишком быстро едет, чтобы выйти.
ks-crew-vehicle-exit-no-floor = Снаружи нет пола, выходить некуда.

ks-crew-vehicle-run-over = { CAPITALIZE($vehicle) } сбивает { $victim }!
ks-crew-vehicle-crash-lockout = От удара заглох двигатель!

ks-crew-vehicle-alert-ammo-name = Патроны
ks-crew-vehicle-alert-ammo-desc = Сколько патронов осталось в выбранном оружии.
ks-crew-vehicle-select-weapon-examine = Стреляет { $weapon }: патронов осталось { $rounds }.

ks-crew-vehicle-ammo-port-examine = В заряжаемом оружии [color=yellow]{ $count }[/color] из { $capacity } патронов.
ks-crew-vehicle-ammo-port-loaded = Заряжено патронов: { $count }.
ks-crew-vehicle-ammo-port-full = Оружие полностью заряжено.
ks-crew-vehicle-ammo-port-wrong-ammo = Это не подходит к этому оружию.
ks-crew-vehicle-ammo-port-no-weapon = Здесь нечего заряжать.
ks-crew-vehicle-ammo-port-chambered = В казённике: [color=yellow]{ $round }[/color].
ks-crew-vehicle-ammo-port-verb-unload = Разрядить
ks-crew-vehicle-ammo-port-unloaded = Вы вынимаете { $round }.
ks-crew-vehicle-ammo-port-empty = Ничего не заряжено.

ks-crew-vehicle-ride-verb-climb-down = Слезть
ks-crew-vehicle-ride-full = Наверху больше нет места.
ks-crew-vehicle-ride-nowhere-to-climb-down = Слезть некуда: всё вокруг занято.
ks-crew-vehicle-ride-climb-down-first = Сначала слезьте.

ks-crew-vehicle-intercom-verb = { $enabled ->
    [true] Выключить интерком
   *[false] Включить интерком
}
ks-crew-vehicle-intercom-examine = Интерком [color=yellow]{ $enabled ->
    [true] включён
   *[false] выключен
}[/color].
ks-crew-vehicle-intercom-switched = { $enabled ->
    [true] Вы включаете интерком.
   *[false] Вы выключаете интерком.
}
ks-crew-vehicle-intercom-none = В этой машине нет интеркома.

ks-crew-vehicle-alert-pinned-name = [color=red]Придавлен[/color]
ks-crew-vehicle-alert-pinned-desc = Вас придавило машиной. Нажмите или сопротивляйтесь, чтобы выбраться. Освободит и то, что машина сдвинется или вас вытащат.
ks-crew-vehicle-pinned-under = { CAPITALIZE($vehicle) } придавливает вас!
ks-crew-vehicle-pinned-others = { CAPITALIZE($vehicle) } придавливает { $victim }!
ks-crew-vehicle-pin-released = Вас больше не придавливает.
ks-crew-vehicle-pin-escaped = Вы выбираетесь из-под машины.
ks-crew-vehicle-pin-escaping = Вы начинаете выбираться из-под машины.
ks-crew-vehicle-pinned-examine = { CAPITALIZE(SUBJECT($victim)) } [color=red]{ GENDER($victim) ->
    [female] придавлена
    [epicene] придавлены
   *[other] придавлен
} { $vehicle }[/color].
ks-crew-vehicle-pinned-wall = { CAPITALIZE($vehicle) } прижимает вас к стене!
ks-crew-vehicle-pinning = Вы прижимаете { $victim } к стене.
ks-crew-vehicle-pin-escaping-wall = Вы начинаете выбираться из-под машины, прижавшей вас к стене.
ks-crew-vehicle-pin-escaped-wall = Вы вырываетесь из-под машины.
ks-crew-vehicle-pinned-wall-examine = { CAPITALIZE(SUBJECT($victim)) } [color=red]{ GENDER($victim) ->
    [female] прижата
    [epicene] прижаты
   *[other] прижат
} к стене { $vehicle }[/color].
