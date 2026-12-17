cmd-ksresolveallpipespawnersongrid-desc = НЕОБРАТИМО: удаляет все маркеры-спавнеры труб на сетке и сразу создаёт настоящие трубы, которые они заменяют.
cmd-ksresolveallpipespawnersongrid-help =
    Использование: ksresolveallpipespawnersongrid <gridUid>
    ВНИМАНИЕ: это нельзя отменить. Каждый самоформирующийся спавнер труб на сетке УДАЛЯЕТСЯ и заменяется настоящими
    трубами, подогнанными под соседние. Команда работает на неинициализированных картах, в этом её смысл: иначе
    маркеры остаются маркерами до инициализации карты. Запускайте её, только если трубы должны стать окончательными.

cmd-ksresolveallpipespawnersongrid-invalid-args = Ожидается ровно один аргумент: сетка.
cmd-ksresolveallpipespawnersongrid-bad-uid = «{$value}» не является корректным идентификатором сущности.
cmd-ksresolveallpipespawnersongrid-not-a-grid = {$uid} не существует или не является сеткой.
cmd-ksresolveallpipespawnersongrid-success = Обработано спавнеров труб: {$count}, сетка {$grid}. Маркеры удалены, трубы созданы.
cmd-ksresolveallpipespawnersongrid-grid-completion = <gridUid>
