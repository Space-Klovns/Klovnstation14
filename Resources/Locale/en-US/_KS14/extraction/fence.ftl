ks-extraction-fence-closed = The hatch is shut. Nobody's buying.
ks-extraction-fence-refused = The fence pushes { THE($item) } back. Not from the pocket, not interested.
ks-extraction-fence-sold = { CAPITALIZE(THE($item)) } goes through the hatch. { $scrip } scrip.
ks-extraction-fence-sold-many = { $count } items go through the hatch. { $scrip } scrip.
ks-extraction-fence-refused-none = The fence has nothing to buy.
ks-extraction-fence-refused-too-many = The fence waves you off. Too much at once: sell it in smaller lots.
ks-extraction-fence-not-contractor = The fence won't deal with you.
# Takes $amount, for languages whose noun follows the count; English scrip doesn't.
ks-extraction-fence-currency = scrip
ks-extraction-board-empty = No contracts closed yet.
ks-extraction-board-examine-header = [bold]Tally[/bold]
ks-extraction-board-examine-line = { $rank }. { ESCAPE($name) }: { $score } ({ $extractions ->
    [one] { $extractions } run
   *[other] { $extractions } runs
})
ks-extraction-roundend-header = [bold]The fence's tally:[/bold]
ks-extraction-roundend-line = { $rank }. { ESCAPE($name) }: { $score } { $score ->
    [one] point
   *[other] points
}, { $scrip } scrip left
ks-extraction-roundend-none = Nobody brought anything back.
ks-extraction-fence-sold-bounty = The fence pays a bounty. { $scrip } scrip, { $bonus } of it the bounty.
