cmd-ks_minigames_list-desc = Выводит список всех лобби мини-игр.
cmd-ks_minigames_list-help = Использование: { $command }
cmd-ks_minigames_list-none = Лобби мини-игр нет.
cmd-ks_minigames_list-line = №{ $id } { $minigame } | хост { $host } | { $phase } | участники (готовы { $ready }/{ $total }): { $members } | { $settings }
cmd-ks_minigames_list-no-settings = настройки по умолчанию
cmd-ks_minigames_list-phase-gathering = Сбор игроков
cmd-ks_minigames_list-phase-ingame = Идёт игра
cmd-ks_minigames_list-phase-ending = Завершается

cmd-ks_minigame_close-desc = Закрывает лобби мини-игры. Идущий матч завершается, всех возвращают.
cmd-ks_minigame_close-help = Использование: { $command } <id лобби>
cmd-ks_minigame_close-done = Лобби №{ $id } закрыто.

cmd-ks_minigame_kick-desc = Убирает игрока из лобби мини-игры на любой стадии.
cmd-ks_minigame_kick-help = Использование: { $command } <id лобби> <игрок>
cmd-ks_minigame_kick-done = { $name } убран из лобби №{ $id }.

cmd-ks_minigame_start-desc = Принудительно запускает собирающееся лобби, как если бы хост нажал «Старт». Обычные проверки запуска действуют.
cmd-ks_minigame_start-help = Использование: { $command } <id лобби>
cmd-ks_minigame_start-done = Лобби №{ $id } скоро начнётся.

cmd-ks_minigame_end-desc = Немедленно завершает идущий матч без победителя.
cmd-ks_minigame_end-help = Использование: { $command } <id лобби>
cmd-ks_minigame_end-done = Матч лобби №{ $id } завершён.

cmd-ks_minigame_create-desc = Создаёт лобби с вами в роли хоста, игнорируя перезарядку создания и лимиты лобби. Нужно быть призраком.
cmd-ks_minigame_create-help = Использование: { $command } <id мини-игры>
cmd-ks_minigame_create-hint = Id мини-игры
cmd-ks_minigame_create-done = Создано лобби №{ $id }.

cmd-ks_minigame_resetcooldown-desc = Сбрасывает перезарядки создания лобби у игрока.
cmd-ks_minigame_resetcooldown-help = Использование: { $command } <игрок>
cmd-ks_minigame_resetcooldown-done = Сброшено { $count } { $count ->
    [one] действующая перезарядка
    [few] действующие перезарядки
   *[other] действующих перезарядок
} у { $name }.

cmd-ks-minigame-admin-wrong-args = Неверное число аргументов. { $help }
cmd-ks-minigame-admin-bad-lobby = «{ $value }» не является id лобби.
cmd-ks-minigame-admin-no-player = Игрока с именем { $name } нет.
cmd-ks-minigame-admin-player-only = Это может выполнить только игрок.
cmd-ks-minigame-admin-lobby-hint = Id лобби
cmd-ks-minigame-admin-player-hint = Игрок
