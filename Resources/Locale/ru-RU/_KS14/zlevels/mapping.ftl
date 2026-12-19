cmd-zlevel_savestack-desc = Сохраняет все z-уровни стопки в один файл вместе со связями между ними. Не сохраняет карты после инициализации без принуждения.
cmd-zlevel_savestack-help = Использование: {$command} <MapID> <Path> [force]
cmd-zlevel_savestack-hint-map = <MapID>
cmd-zlevel_savestack-hint-path = <Path>
cmd-zlevel_savestack-hint-force = [bool]
cmd-zlevel_savestack-not-exist = Целевая карта не существует.
cmd-zlevel_savestack-init-warning = Попытка сохранить стопку с уже инициализированной картой без принуждения.
cmd-zlevel_savestack-attempt = Попытка сохранить карт: {$count} в {$path}.
cmd-zlevel_savestack-success = Стопка успешно сохранена.
cmd-zlevel_savestack-error = Не удалось сохранить стопку! Подробности в логе сервера.

cmd-zlevel_loadstack-desc = Загружает карты из файла стопки, связанными так, как они были сохранены. Карты на паузе и не инициализированы.
cmd-zlevel_loadstack-help = Использование: {$command} <Path>
cmd-zlevel_loadstack-hint-path = <Path>
cmd-zlevel_loadstack-success = Загружено: {$path}. Id карт снизу вверх: {$mapIds}.
cmd-zlevel_loadstack-error = Не удалось загрузить стопку! Подробности в логе сервера.

cmd-zlevel_mapping-desc = Загружает файл стопки и начинает маппинг на её нижнем z-уровне, как команда mapping.
cmd-zlevel_mapping-help = Использование: {$command} <Path>
cmd-zlevel_mapping-hint-path = <Path>
cmd-zlevel_mapping-success = Загружено для маппинга: {$path}. Id карт снизу вверх: {$mapIds}.
