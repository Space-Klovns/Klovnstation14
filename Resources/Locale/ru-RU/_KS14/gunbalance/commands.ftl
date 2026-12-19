cmd-ks-gunbalance-desc = Таблицы времени убийства из оружия при разной броне и дальности, урон патронов и цены в талонах, которые из них следуют.
cmd-ks-gunbalance-help =
    Использование: ks_gunbalance <guns|ttk|ammo|mags|price> [Id,Id...|all] [параметр=значение...]
      guns   что стреляет каждое оружие в заводской заправке
      ttk    секунды до выведения цели из строя по броне и дальности
      ammo   урон патрона сквозь каждую броню
      mags   магазины и коробки: переносимый урон и цена относительно опорного магазина
      price  цена каждого оружия в талонах по степенной зависимости через опорное оружие
    Параметры: filter=текст (id оружия содержит текст), ranges=2,5,10, armor=имя:Одежда+Одежда (добавляет или заменяет набор),
      width= (ширина цели, клетки), semicap= (выстрелов в секунду из полуавтомата), reload= (секунды), wielded=false (оружие с бонусом хвата без хвата), dead=true (до смерти, а не до критического состояния),
      anchor=Id:цена, exp= (показатель степени), knee=Id|none, exp2= (показатель выше оружия-перегиба), endurance= (вес числа убийств за магазин), save=файл.txt (также пишет в папку ks_gunbalance данных сервера).
    Запускайте в консоли выделенного сервера или от имени администратора.
cmd-ks-gunbalance-saved = Сохранено в { $path } в пользовательских данных сервера.
cmd-ks-gunbalance-bad-number = «{ $value }» не подходит для параметра { $option }.
cmd-ks-gunbalance-unknown-prototype = Нет прототипа «{ $id }».
cmd-ks-gunbalance-bad-anchor = Опорный «{ $id }» посчитать нельзя: это должно быть оружие (или магазин), стреляющее снарядами.
cmd-ks-gunbalance-ttk-header = Секунды до выведения из строя цели с { $health } здоровья до { $state ->
    [critical] критического состояния
   *[dead] смерти
    } (ширина цели { $width } клетки; оружие с бонусом хвата { $wielded ->
    [yes] с хватом
   *[no] без хвата
    }). Скорострельность, разброс, спад урона и перезарядки учтены; «-» значит никогда.
cmd-ks-gunbalance-ammo-header = Урон одного нажатия на спуск сквозь каждую броню, без спада урона, все дробинки попадают.
cmd-ks-gunbalance-mags-header = Цены магазинов пропорциональны переносимому урону, через { $anchor } = { $price }.
cmd-ks-gunbalance-price-header = Цены по числу убийств в секунду на дальностях и бронях модели, через { $anchor } = { $price }, показатель { $exponent }, выше { $knee } — { $upper }.
cmd-ks-gunbalance-hint-subcommand = Подкоманда
cmd-ks-gunbalance-hint-options = Id и пары параметр=значение
cmd-ks-gunbalance-bad-file = «{ $file }» — не простое имя файла.
cmd-ks-gunbalance-skipped = Пропущено: { $list }
cmd-ks-gunbalance-bad-knee = Оружие-перегиб «{ $knee }» должно оцениваться выше опорного «{ $anchor }»; knee=none — один показатель степени.
cmd-ks-gunbalance-col-gun = оружие
cmd-ks-gunbalance-col-rate = темп
cmd-ks-gunbalance-col-mag = магазин
cmd-ks-gunbalance-col-ammo = патрон
cmd-ks-gunbalance-col-magazine = магазин (id)
cmd-ks-gunbalance-col-dmg = урон/снаряд
cmd-ks-gunbalance-col-spread = разброс, °
cmd-ks-gunbalance-col-falloff = спад урона
cmd-ks-gunbalance-col-ap = бронебойность %
cmd-ks-gunbalance-col-note = примечание
cmd-ks-gunbalance-col-armor = броня
cmd-ks-gunbalance-col-dmg-hit = урон/попад.
cmd-ks-gunbalance-col-round = патрон
cmd-ks-gunbalance-col-pellets = дробинок
cmd-ks-gunbalance-col-raw = без брони
cmd-ks-gunbalance-col-carried = переносимый урон
cmd-ks-gunbalance-col-price = цена
cmd-ks-gunbalance-col-kills-s = убийств/с
cmd-ks-gunbalance-col-kills-mag = убийств/маг.
cmd-ks-gunbalance-col-vs-anchor = к опорному
cmd-ks-gunbalance-unsupported-not-a-gun = не оружие
cmd-ks-gunbalance-unsupported-no-ammo = без патронов или стреляет лучом
cmd-ks-gunbalance-unsupported-not-a-projectile = не стреляет снарядом
cmd-ks-gunbalance-never-kills = никогда не выводит цель из строя
