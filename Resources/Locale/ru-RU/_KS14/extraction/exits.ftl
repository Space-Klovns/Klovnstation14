ks-extraction-toll-insufficient = ПЛАТНЫЙ ШЛЮЗ: ТРЕБУЕТСЯ { $price } СКРИПА. У ВАС { $balance }.
ks-extraction-toll-not-contractor = ПЛАТНЫЙ ШЛЮЗ: ТОЛЬКО СКРИП ПОДРЯДЧИКОВ.
ks-extraction-toll-closed = ПЛАТНЫЙ ШЛЮЗ: КАССА ЗАКРЫТА. НЕТ УЧЁТА.
ks-extraction-toll-accepted = Платный шлюз берёт { $price } скрипа.
ks-extraction-toll-examine = На экране: ПЛАТА { $price } СКРИПА.

ks-extraction-crate-pad-empty = ГРУЗОВАЯ ПЛОЩАДКА: ЛЮЛЬКА ПУСТА. ЗАГРУЗИТЕ ЯЩИК ПО МАНИФЕСТУ.
ks-extraction-crate-pad-unstamped = ГРУЗОВАЯ ПЛОЩАДКА: ЯЩИКА НЕТ В МАНИФЕСТЕ ОБЪЕКТА.
ks-extraction-crate-pad-stale = ГРУЗОВАЯ ПЛОЩАДКА: ЯЩИК ИЗ ПРЕЖНЕГО МАНИФЕСТА.
ks-extraction-crate-pad-spent = ГРУЗОВАЯ ПЛОЩАДКА: ЯЩИК УЖЕ ДОСТАВЛЕН.
ks-extraction-crate-pad-delivered = Грузовая площадка записывает ящик на вас: { $score } очков.
ks-extraction-crate-pad-dead = Грузовая площадка закрыта. Рейд, которому она служила, окончен.
ks-extraction-crate-pad-charging = Грузовая площадка вызывает капсулу для { $user }.
ks-extraction-crate-pad-examine = { $live ->
    [true] Люлька площадки принимает один ящик по манифесту. Капсула поднимает его вместе с тем, кто его загрузил.
   *[false] Грузовая площадка закрыта.
}
ks-extraction-crate-pad-slot = люлька
ks-extraction-condition-toll = Плата
ks-extraction-condition-power = Нужно питание
ks-extraction-condition-crate = Нужен ящик
