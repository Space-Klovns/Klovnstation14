ks-threshold-gate-examined-status = Он [color={ $enabled ->
    [true] green]включён
   *[false] red]выключен
}[/color].
ks-threshold-gate-examined-tolerance = Он пропускает газ и жидкость, пока вход { $inverted ->
    [true] дальше чем на
   *[false] не дальше чем на
} [color=lightblue]{ NATURALFIXED($tolerance, 1) } К[/color] от [color=lightblue]{ NATURALFIXED($temperature, 1) } К[/color].
ks-threshold-gate-examined-range = Он пропускает газ и жидкость, пока температура входа { $inverted ->
    [true] вне диапазона
   *[false] в диапазоне
} от [color=lightblue]{ NATURALFIXED($minimum, 1) } К[/color] до [color=lightblue]{ NATURALFIXED($maximum, 1) } К[/color].
ks-threshold-gate-examined-pressure = Он пропускает газ и жидкость, пока давление на входе { $inverted ->
    [true] ниже
   *[false] не ниже
} [color=lightblue]{ NATURALFIXED($pressure, 1) } кПа[/color].

ks-threshold-gate-verb-on = Включить
ks-threshold-gate-verb-off = Выключить

ks-threshold-gate-unanchor-on = Сначала выключите его!

ks-threshold-gate-ui-on = Вкл.
ks-threshold-gate-ui-off = Выкл.
ks-threshold-gate-ui-status-heading = Состояние
ks-threshold-gate-ui-inlet-temperature = Температура на входе
ks-threshold-gate-ui-inlet-pressure = Давление на входе
ks-threshold-gate-ui-value-kelvin = { NATURALFIXED($value, 1) } К
ks-threshold-gate-ui-value-kilopascal = { NATURALFIXED($value, 1) } кПа
ks-threshold-gate-ui-flow = Шлюз
ks-threshold-gate-ui-flowing = Пропускает
ks-threshold-gate-ui-closed = Закрыт
ks-threshold-gate-ui-operation-heading = Работа
ks-threshold-gate-ui-criteria-label = Условие
ks-threshold-gate-ui-criteria-temperature = Температура
ks-threshold-gate-ui-criteria-pressure = Давление
ks-threshold-gate-ui-criteria-both = Оба
ks-threshold-gate-ui-not-used = Не используется в этом режиме
ks-threshold-gate-ui-temperature-heading = Температура
ks-threshold-gate-ui-mode-label = Режим
ks-threshold-gate-ui-mode-tolerance = Допуск
ks-threshold-gate-ui-mode-range = Мин-макс
ks-threshold-gate-ui-target = Цель
ks-threshold-gate-ui-tolerance = Допуск
ks-threshold-gate-ui-minimum = Минимум
ks-threshold-gate-ui-maximum = Максимум
ks-threshold-gate-ui-temperature-inverted-off = Открыт в этих пределах
ks-threshold-gate-ui-temperature-inverted = Открыт вне этих пределов
ks-threshold-gate-ui-pressure-heading = Давление
ks-threshold-gate-ui-pressure = Давление
ks-threshold-gate-ui-pressure-inverted-off = Открыт при этом давлении и выше
ks-threshold-gate-ui-pressure-inverted = Открыт ниже этого давления
ks-threshold-gate-ui-unit-kelvin = К
ks-threshold-gate-ui-unit-kilopascal = кПа
