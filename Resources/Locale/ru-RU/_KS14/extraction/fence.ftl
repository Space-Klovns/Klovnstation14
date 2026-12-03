ks-extraction-fence-closed = Люк закрыт. Никто ничего не покупает.
ks-extraction-fence-refused = Скупщик отталкивает { THE($item) } обратно. Не из кармана — не интересно.
ks-extraction-fence-sold = { CAPITALIZE(THE($item)) } уходит в люк. { $scrip } { $scrip ->
    [one] скрип
    [few] скрипа
   *[many] скрипов
}.
ks-extraction-board-empty = Пока ни одного закрытого контракта.
ks-extraction-board-examine-header = [bold]Счёт[/bold]
ks-extraction-board-examine-line = { $rank }. { ESCAPE($name) }: { $score } ({ $extractions ->
    [one] { $extractions } вылазка
    [few] { $extractions } вылазки
   *[many] { $extractions } вылазок
})
ks-extraction-roundend-header = [bold]Счёт скупщика:[/bold]
ks-extraction-roundend-line = { $rank }. { ESCAPE($name) }: { $score } { $score ->
    [one] очко
    [few] очка
   *[many] очков
}, { $scrip ->
    [one] остался { $scrip } скрип
    [few] осталось { $scrip } скрипа
   *[many] осталось { $scrip } скрипов
}
ks-extraction-roundend-none = Никто ничего не вынес.
