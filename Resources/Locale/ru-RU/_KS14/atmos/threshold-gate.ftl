ks-threshold-gate-examined-status = Он [color={ $enabled ->
    [true] green]включён
   *[false] red]выключен
}[/color].
ks-threshold-gate-examined-tolerance = Он пропускает газ, пока вход { $inverted ->
    [true] дальше чем на
   *[false] не дальше чем на
} [color=lightblue]{ $tolerance } К[/color] от [color=lightblue]{ $temperature } К[/color].
ks-threshold-gate-examined-range = Он пропускает газ, пока температура входа { $inverted ->
    [true] вне диапазона
   *[false] в диапазоне
} от [color=lightblue]{ $minimum } К[/color] до [color=lightblue]{ $maximum } К[/color].
ks-threshold-gate-examined-pressure = Он пропускает газ, пока давление на входе { $inverted ->
    [true] ниже
   *[false] не ниже
} [color=lightblue]{ $pressure } кПа[/color].

ks-threshold-gate-verb-on = Включить
ks-threshold-gate-verb-off = Выключить

ks-threshold-gate-unanchor-on = Сначала выключите его!

ks-threshold-gate-ui-title = Пороговый шлюз
ks-threshold-gate-ui-set = Задать
ks-threshold-gate-ui-max = Макс.
ks-threshold-gate-ui-target = Цель (К):
ks-threshold-gate-ui-tolerance = Допуск (К):
ks-threshold-gate-ui-minimum = Минимум (К):
ks-threshold-gate-ui-maximum = Максимум (К):
ks-threshold-gate-ui-pressure = Давление (кПа):
ks-threshold-gate-ui-mode-label = Режим:
ks-threshold-gate-ui-mode-tolerance = Допуск
ks-threshold-gate-ui-mode-range = Мин-макс
ks-threshold-gate-ui-criteria-label = Условие:
ks-threshold-gate-ui-criteria-temperature = Температура
ks-threshold-gate-ui-criteria-pressure = Давление
ks-threshold-gate-ui-criteria-both = Оба
ks-threshold-gate-ui-temperature-heading = Температура
ks-threshold-gate-ui-pressure-heading = Давление
ks-threshold-gate-ui-temperature-inverted = Открыт вне этих пределов
ks-threshold-gate-ui-pressure-inverted = Открыт ниже этого давления
ks-threshold-gate-ui-operation-heading = Работа
ks-threshold-gate-ui-pressure-inverted-off = Открыт при этом давлении и выше
ks-threshold-gate-ui-not-used = Не используется в этом режиме
ks-threshold-gate-ui-temperature-inverted-off = Открыт в этих пределах
ks-threshold-gate-ui-max-tooltip = Задать максимум равным наибольшей температуре шлюза, чтобы ограничивал только минимум.
