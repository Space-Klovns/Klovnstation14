ks-extraction-pad-closed = Площадка не светится. { $state ->
    [waiting] Следующий рейд откроется через { $minutes } { $minutes ->
        [one] минуту
        [few] минуты
       *[other] минут
    }.
    [preparing] Следующий рейд ещё прокладывается.
    [closing] Рейд закрывается.
   *[other] Рейдов на сегодня больше нет.
}
ks-extraction-pad-charging = Площадка гудит: на неё встаёт { $user }.
ks-extraction-pad-open = Площадка загорается: рейд открыт.
ks-extraction-pad-closing = Площадка мигает: рейд закрывается. Кто остался внутри, уже не вернётся.
ks-extraction-pad-cycling = Площадка гаснет: рейд стирается.
ks-extraction-pad-examine = { $state ->
    [open] Она ровно светится. Рейд закроется через { $minutes } { $minutes ->
        [one] минуту
        [few] минуты
       *[other] минут
    }.
    [waiting] Она не светится. Следующий рейд откроется через { $minutes } { $minutes ->
        [one] минуту
        [few] минуты
       *[other] минут
    }.
    [preparing] Она не светится. Следующий рейд ещё прокладывается.
    [closing] Она мигает. Рейд закрывается.
   *[other] Она не светится. Рейдов на сегодня больше нет.
}
ks-extraction-beacon-dead = Маяк мёртв. Рейд, к которому он вёл, окончен.
ks-extraction-beacon-charging = Маяк захватывает { $user }.
ks-extraction-beacon-examine = { $live ->
    [true] Он пульсирует, готовый вытянуть вас домой.
   *[false] Он мёртв.
}
ks-escape-pod-bay-no-power = ОТСЕК КАПСУЛ ОТКЛЮЧЁН - В ЭТОМ СЕКТОРЕ НЕТ ПИТАНИЯ
ks-escape-pod-bay-power-restored = Пусковая люлька отсека капсул снова гудит. Питание восстановлено.
ks-escape-pod-bay-power-lost = Пусковая люлька отсека капсул гаснет. Питания нет.
ks-escape-pod-bay-spent = Отсек капсул пуст. Капсула ушла.
ks-escape-pod-bay-dead = Отсек капсул закрыт. Рейд, которому он служил, окончен.
ks-escape-pod-bay-charging = Отсек капсул начинает обратный отсчёт запуска для { $user }.
ks-escape-pod-bay-examine = { $live ->
    [true] Капсула стоит в люльке, готовая к запуску.
   *[false] Отсек капсул закрыт.
}
