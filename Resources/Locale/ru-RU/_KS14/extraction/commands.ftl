ks-raid-admin-no-rule = Раунд извлечения не идёт.
ks-raid-admin-no-raid = Сейчас нет карты рейда.

ks-raid-regenerate-command-desc = Немедленно очищает текущий рейд и открывает вместо него новый, не заканчивая раунд, каким бы по списку этот рейд ни был.
ks-raid-regenerate-command-help = Использование: ks_raid_regenerate [тема] [сид]. Тема — id темы рейда, либо - для случайной из тем самого рейда. Сид при той же теме создаёт ту же карту; если его не указать, берётся новый случайный. Все на карте рейда погибают и отправляются обратно, как в конце рейда.
ks-raid-regenerate-command-bad-theme = «{ $theme }» не является темой рейда.
ks-raid-regenerate-command-bad-seed = «{ $seed }» не является целым числом.
ks-raid-regenerate-command-refused = Раунд уже заканчивается, перегенерировать нечего.
ks-raid-regenerate-command-done = Очищено, рейд { $raid } генерируется заново из сида { $seed }.
ks-raid-regenerate-command-completion-theme = [id темы или - для случайной]
ks-raid-regenerate-command-completion-seed = [сид, целое число]

ks-raid-time-command-desc = Задаёт оставшееся время открытого рейда.
ks-raid-time-command-help = Использование: ks_raid_time <секунды>. Рейд закончится, и начнётся очистка, через столько секунд. 0 — закончить немедленно. Предупреждения, которые ещё впереди нового времени, прозвучат снова. Только пока рейд открыт.
ks-raid-time-command-bad-seconds = «{ $seconds }» не является числом секунд от 0 до месяца.
ks-raid-time-command-not-active = Рейд не открыт: в этой фазе время задать нельзя.
ks-raid-time-command-done = Рейд закончится через { $seconds } с.
ks-raid-time-command-completion = <секунды>

ks-raid-power-command-desc = Включает или выключает питание комплекса рейда, как на его генераторе.
ks-raid-power-command-help = Использование: ks_raid_power <on|off>. Игрок может снова переключить генератор. Включение не чинит перерезанный кабель и разрушенную станцию.
ks-raid-power-command-no-plant = На этой карте рейда не осталось генератора, который можно переключить.
ks-raid-power-command-done = { $on ->
    [true] Питание рейда включено.
   *[false] Питание рейда выключено.
}
ks-raid-power-command-completion = <on|off>

ks-raid-response-command-desc = Отправляет группу реагирования объекта в открытый рейд сейчас, независимо от её триггеров.
ks-raid-response-command-help = Использование: ks_raid_response. Как от триггера, но при любом оставшемся времени: после задержки правила отключается питание (если оно ещё есть) и открываются разрывы, затем через них выходят отряды и идут к центру. Один раз за рейд.
ks-raid-response-command-not-active = Нет открытого рейда: отправлять реагирование некуда.
ks-raid-response-command-refused = У этого рейда нет реагирования, или оно уже отправлено или отменено.
ks-raid-response-command-done = Группа реагирования в пути.

ks-raid-override-command-desc = Запускает, останавливает или показывает досрочную очистку Закрашенных на пульте в ядре.
ks-raid-override-command-help = Использование: ks_raid_override <start|stop|status>. start: сразу сократить оставшееся время рейда до отсчёта перехвата, без разогрева; смерть расчёта его не останавливает, только подрядчик у пульта, питание или stop. stop: снять разогреваемый или идущий перехват и вернуть время конца как было (но не раньше текущего, так что заданное за это время ks_raid_time сохраняется). status: стадия, остаток разогрева, расчёт, оставшееся время как было и как есть. -1 значит нет.
ks-raid-override-command-none = В этом рейде нет перехвата.
ks-raid-override-command-start-refused = Запустить нельзя: он уже идёт, нет пульта или осталось слишком мало времени.
ks-raid-override-command-start-done = Перехват запущен.
ks-raid-override-command-stop-refused = Никакой перехват не разогревается и не идёт.
ks-raid-override-command-stop-done = Перехват снят.
ks-raid-override-command-status = Перехват: { $stage }. До конца разогрева { $windup } с, расчёт { $crew }, пульт { $console }. Осталось до него { $original } с, сейчас { $remaining } с.
ks-raid-override-command-completion = <start|stop|status>

ks-raid-state-command-desc = Выводит текущий рейд: его место в раунде, фазу, тему, сид, оставшееся время, комнаты, NPC и питание.
ks-raid-state-command-help = Использование: ks_raid_state. Сид — тот, что создал именно эту карту: передайте его ks_raid_regenerate вместе с темой, чтобы создать её снова.
ks-raid-state-command-phase = Рейд { $raid } из { $total }, фаза: { $phase ->
    [intermission] перерыв
    [generating] генерация
    [active] идёт
    [collapsing] очистка
   *[finished] окончен
}
ks-raid-state-command-time = Осталось: { $seconds } с
ks-raid-state-command-no-raid = Сейчас нет карты рейда.
ks-raid-state-command-theme = Тема: { $theme }, сид: { $seed } (попытка { $attempts })
ks-raid-state-command-zone = Зона { $zone }: комнат — { $rooms }
ks-raid-state-command-npcs = NPC: { $count }
ks-raid-state-command-npc-kind = { "  " }{ $kind }: { $count }
ks-raid-state-command-power = Питание: { $power ->
    [on] включено
    [off] выключено
   *[none] нет, у темы нет станции
}

ks-raid-tp-command-desc = Телепортирует ваше тело в место открытого рейда.
ks-raid-tp-command-help = Использование: ks_raid_tp <insertion|connector|plant|beacon> [номер]. Точки высадки и шлюзы нумеруются с 0 в порядке списка карты (0, если не указан). Станция — генератор в ядре; маяк — ближайший к вам маяк эвакуации.
ks-raid-tp-command-bad-index = «{ $index }» не является целым числом.
ks-raid-tp-command-no-body = У вас нет тела, которое можно переместить.
ks-raid-tp-command-no-destination = В этом рейде нет места «{ $target }» с номером { $index }.
ks-raid-tp-command-stuck = Вас сейчас нельзя переместить: вы пристёгнуты к чему-то, что не отпускает.
ks-raid-tp-command-done = Телепортирован: { $target }.
ks-raid-tp-command-completion-target = <insertion|connector|plant|beacon>
ks-raid-tp-command-completion-index = [номер с 0]
