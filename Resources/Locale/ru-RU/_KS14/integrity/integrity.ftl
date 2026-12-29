cmd-kssync-desc = Подтверждает сессию этого клиента на сервере. Игра отправляет её сама.
cmd-kssync-help = Использование: kssync <код>

cmd-ksintegritycheck-desc = Показывает, что античит думает об игроке, и проверяет его клиент ещё раз.
cmd-ksintegritycheck-help = Использование: ksintegritycheck <имя пользователя>
cmd-ksintegritycheck-hint = <имя пользователя>
cmd-ksintegritycheck-status = { $player }: { $status }
cmd-ksintegritycheck-evidence = Найдено: { $evidence }
cmd-ksintegritycheck-challenged = Отправлена новая проверка. Если она найдёт что-то новое, администраторы получат оповещение.
cmd-ksintegritycheck-not-challenged = Новая проверка не отправлена: античит выключен, игрок освобождён от проверок или проверка уже идёт.

ks-integrity-alert-flagged = { $player } использует ИЗМЕНЁННЫЙ КЛИЕНТ, скорее всего для читов. Найдено: { $evidence }
ks-integrity-alert-suspicious = Клиент игрока { $player } ведёт себя подозрительно. Это не доказательство. Найдено: { $evidence }
ks-integrity-alert-no-response = Клиент игрока { $player } перестал отвечать на проверки античита. Возможно, это задержка сети или клиент их блокирует.
ks-integrity-alert-incomplete = Клиент игрока { $player } раз за разом отвечает на проверки античита, не выполнив их все. Возможно, он просто медленный. Это не свидетельство читов.
ks-integrity-alert-wrap = [bold]АНТИЧИТ: { $message }[/bold]

ks-integrity-player-tab-header = Античит
ks-integrity-player-tab-tooltip = Что античит думает о клиенте игрока. Наведите курсор на игрока, чтобы увидеть найденное.
ks-integrity-player-tab-evidence = Античит нашёл: { $evidence }

ks-integrity-status-disabled = Выкл.
ks-integrity-status-exempt = Освобождён
ks-integrity-status-clean = Чисто
ks-integrity-status-pending = Ожидание
ks-integrity-status-incomplete = Неполно
ks-integrity-status-no-response = Нет ответа
ks-integrity-status-suspicious = Подозрение
ks-integrity-status-flagged = Изменён
