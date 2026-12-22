ks-extraction-fence-closed = Люк закрыт. Никто ничего не покупает.
ks-extraction-fence-refused = Скупщик отталкивает { THE($item) } обратно. Не из кармана — не интересно.
ks-extraction-fence-sold = { CAPITALIZE(THE($item)) } уходит в люк. { $scrip } { $scrip ->
    [one] талон
    [few] талона
   *[many] талонов
}.
ks-extraction-fence-sold-many = { $count } { $count ->
    [one] предмет уходит
    [few] предмета уходят
   *[many] предметов уходят
} в люк. { $scrip } { $scrip ->
    [one] талон
    [few] талона
   *[many] талонов
}.
ks-extraction-fence-refused-none = Скупщику нечего покупать.
ks-extraction-fence-refused-too-many = Скупщик отмахивается: слишком много за раз. Продавайте частями.
ks-extraction-fence-not-contractor = Скупщик с вами не говорит.
ks-extraction-fence-currency = { $amount ->
    [one] талон
    [few] талона
   *[many] талонов
}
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
    [one] остался { $scrip } талон
    [few] осталось { $scrip } талона
   *[many] осталось { $scrip } талонов
}
ks-extraction-roundend-none = Никто ничего не вынес.
ks-extraction-fence-sold-bounty = Скупщик платит награду. { $scrip } { $scrip ->
    [one] талон
    [few] талона
   *[many] талонов
}, из них { $bonus } — награда.

# Content.Shared/_KS14/Extraction/Scoring/KsRaidTokenRedeemExamineSystem.cs
ks-extraction-token-redeem-examine = Используйте в руке, чтобы обналичить сразу за { $percent }% стоимости, даже в рейде. Скупщик платит полностью.
ks-extraction-token-redeem-verb = Обналичить жетон
ks-extraction-token-redeemed = { CAPITALIZE(THE($item)) } обналичен на месте. { $scrip } { $scrip ->
    [one] талон
    [few] талона
   *[many] талонов
}.
ks-extraction-token-redeem-nothing = За { THE($item) } никто ничего не даст.
ks-extraction-token-redeem-closed = Сейчас никто ничего не покупает.
