# The F7 admin menu (Content.Client/_KS14/Administration/AdminMenu)
ks-admin-menu-unknown = Неизвестно

ks-admin-menu-round-section = Раунд
ks-admin-menu-round-controls = Управление раундом
ks-admin-menu-round-id = ID раунда
ks-admin-menu-round-preset = Режим
ks-admin-menu-round-run-level = Стадия
ks-admin-menu-round-time = Время раунда
ks-admin-menu-round-players = Игроки
ks-admin-menu-round-logs = Админ-логи
ks-admin-menu-round-logs-needs-flag = Для чтения админ-логов нужно разрешение Logs.
ks-admin-menu-round-no-preset = Не выбран
ks-admin-menu-round-preset-value = { $title } ({ $id })
ks-admin-menu-round-level = { $level ->
    [lobby] В лобби
    [inround] Раунд идёт
   *[postround] Раунд окончен
}
ks-admin-menu-round-players-value = В сети: { $online }, за раунд: { $total }

# The Players page (Content.Client/_KS14/Administration/AdminMenu/Players)
ks-admin-menu-players-first-seen = Впервые
ks-admin-menu-players-connected = В игре
ks-admin-menu-players-notes = Заметки
ks-admin-menu-players-bans = Баны
ks-admin-menu-players-address = IP
ks-admin-menu-players-links = Ссылки
ks-admin-menu-players-pending = …
ks-admin-menu-players-offline = Не в сети
ks-admin-menu-players-refresh = Снова запросить у сервера даты первого входа, заметки, баны и общие подключения.
ks-admin-menu-players-first-seen-tooltip = Впервые замечен { $time } UTC
ks-admin-menu-players-shared-header-tooltip = Делит подключение с другим аккаунтом.
ks-admin-menu-players-shared-address = { $count ->
    [one] { $count } другой аккаунт последний раз подключался с того же адреса.
    [few] { $count } других аккаунта последний раз подключались с того же адреса.
   *[many] { $count } других аккаунтов последний раз подключались с того же адреса.
}
ks-admin-menu-players-shared-hwid = { $count ->
    [one] { $count } другой аккаунт последний раз подключался с того же оборудования.
    [few] { $count } других аккаунта последний раз подключались с того же оборудования.
   *[many] { $count } других аккаунтов последний раз подключались с того же оборудования.
}
ks-admin-menu-players-shared-with = Общее с: { $names }
ks-admin-menu-players-notes-tooltip = { $notes ->
    [one] { $notes } заметка
    [few] { $notes } заметки
   *[many] { $notes } заметок
}, { $watchlists ->
    [one] { $watchlists } запись в списке наблюдения
    [few] { $watchlists } записи в списке наблюдения
   *[many] { $watchlists } записей в списке наблюдения
}, { $messages ->
    [one] { $messages } сообщение
    [few] { $messages } сообщения
   *[many] { $messages } сообщений
}
ks-admin-menu-players-bans-tooltip = { $servers ->
    [one] { $servers } бан на сервере
    [few] { $servers } бана на сервере
   *[many] { $servers } банов на сервере
}, { $roles ->
    [one] { $roles } бан роли
    [few] { $roles } бана роли
   *[many] { $roles } банов роли
}
ks-admin-menu-players-bans-tooltip-last = { ks-admin-menu-players-bans-tooltip }. Последний, №{ $id }: { $reason }

ks-admin-menu-duration-days = { $days }д { $hours }ч
ks-admin-menu-duration-hours = { $hours }ч { $minutes }м
ks-admin-menu-duration-minutes = { $minutes }м

ks-admin-menu-link-orbit = Облететь этого игрока.
ks-admin-menu-link-jump = Телепортироваться к этому игроку.
ks-admin-menu-link-panel = Открыть панель игрока.
ks-admin-menu-link-logs = Открыть админские логи по этому игроку.
ks-admin-menu-link-notes = Открыть заметки об этом игроке.
ks-admin-menu-link-bans = Открыть список банов этого игрока.
ks-admin-menu-link-no-entity = у него нет тела в игре
ks-admin-menu-link-orbit-needs-ghost = вы не призрак
ks-admin-menu-link-unavailable = { $link } Недоступно: { $reason }.
ks-admin-menu-players-shared-click = Нажмите, чтобы просмотреть все прошлые подключения.
ks-admin-menu-players-details-title = Общие подключения: { $player }
ks-admin-menu-players-details-address = { $count ->
    [one] Ещё 1 аккаунт подключался с того же адреса.
    [few] Ещё { $count } аккаунта подключались с того же адреса.
   *[other] Ещё { $count } аккаунтов подключались с того же адреса.
}
ks-admin-menu-players-details-hwid = { $count ->
    [one] Ещё 1 аккаунт подключался с того же оборудования.
    [few] Ещё { $count } аккаунта подключались с того же оборудования.
   *[other] Ещё { $count } аккаунтов подключались с того же оборудования.
}
ks-admin-menu-players-details-more = ...и ещё { $count }.

# The Bans page (Content.Client/_KS14/Administration/AdminMenu/Bans)
ks-admin-menu-bans-tab = Баны
ks-admin-menu-bans-search = Номер бана, игрок, админ или причина
ks-admin-menu-bans-refresh = Прочитать список заново.
ks-admin-menu-bans-user-chip = Игрок: { $player }
ks-admin-menu-bans-user-clear = Снова показать баны всех игроков.
ks-admin-menu-bans-status-all = Все
ks-admin-menu-bans-status-active = Действующие
ks-admin-menu-bans-status-expired = Истёкшие
ks-admin-menu-bans-status-pardoned = Помилованные
ks-admin-menu-bans-empty = Подходящих банов нет.
ks-admin-menu-bans-previous = Предыдущая страница
ks-admin-menu-bans-next = Следующая страница
ks-admin-menu-bans-page = Страница { $page } из { $pages }, { $total ->
    [one] { $total } бан
    [few] { $total } бана
    [many] { $total } банов
   *[other] { $total } банов
}
ks-admin-menu-bans-id = ID
ks-admin-menu-bans-player = Игрок
ks-admin-menu-bans-reason = Причина
ks-admin-menu-bans-admin = Админ
ks-admin-menu-bans-banned = Выдан
ks-admin-menu-bans-expires = Истекает
ks-admin-menu-bans-pardoned = Помилован
ks-admin-menu-bans-round = Раунд
ks-admin-menu-bans-actions = Действия
ks-admin-menu-bans-permanent = Навсегда
ks-admin-menu-bans-no-admin = Неизвестно
ks-admin-menu-bans-no-player = Только адрес или железо
ks-admin-menu-bans-pardoned-by = { $admin }
ks-admin-menu-bans-time-tooltip = { $time } UTC
ks-admin-menu-bans-reason-click = Нажмите, чтобы прочитать причину целиком.
ks-admin-menu-bans-reason-title = Бан №{ $id }
ks-admin-menu-bans-reason-copy = Копировать
ks-admin-menu-bans-reason-close = Закрыть
ks-admin-menu-bans-action-reason = Прочитать причину целиком.
ks-admin-menu-bans-action-ids = Показать идентификаторы, адреса и железо бана.
ks-admin-menu-bans-action-panel = Открыть панель забаненного игрока.
ks-admin-menu-bans-action-list = Открыть окно списка банов игрока.
ks-admin-menu-bans-action-pardon = Помиловать этот бан.
ks-admin-menu-bans-pardon-confirm = Помиловать?
ks-admin-menu-bans-pardon-not-found = Этого бана больше нет, поэтому никто не помилован.
ks-admin-menu-bans-pardon-already = Этот бан уже помилован.
ks-admin-menu-bans-pardon-failed = Помилование не удалось. Бан не снят; попробуйте ещё раз.
ks-admin-menu-bans-player-tooltip = { $name } ({ $id })
