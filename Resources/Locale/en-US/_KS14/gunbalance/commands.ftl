cmd-ks-gunbalance-desc = Tables of gun time-to-kill against armour at range, round damage, and the scrip prices they work out to.
cmd-ks-gunbalance-help =
    Usage: ks_gunbalance <guns|ttk|ammo|mags|price> [Id,Id...|all] [option=value...]
      guns   what each gun fires, as it comes loaded
      ttk    seconds to bring a target down, per armour and range
      ammo   damage a round does through each armour
      mags   magazines and boxes: damage carried, and a price through an anchor magazine
      price  a scrip price for each gun, on a power law through an anchor gun
    Options: filter=text (gun ids containing it), ranges=2,5,10, armor=name:Clothing+Clothing (adds or replaces a loadout),
      width= (target width, tiles), semicap= (semi-automatic shots a second), reload= (seconds), wielded=false (guns with a wield bonus shot unwielded), dead=true (to death, not critical),
      anchor=Id:price, exp= (price exponent), knee=Id|none, exp2= (the exponent above the knee gun's score), endurance= (weight of kills per magazine against kill rate), save=file.txt (also written under the server's data folder, ks_gunbalance).
    Run it from the console of a headless server, or as an admin.
cmd-ks-gunbalance-saved = Saved to { $path } in the server's user data.
cmd-ks-gunbalance-bad-number = '{ $value }' is not a valid { $option }.
cmd-ks-gunbalance-unknown-prototype = There is no prototype '{ $id }'.
cmd-ks-gunbalance-bad-anchor = The anchor '{ $id }' cannot be worked out: it has to be a gun (or a magazine) that fires a projectile.
cmd-ks-gunbalance-ttk-header = Seconds to bring a target with { $health } health down to { $state } (target { $width } tiles wide, { $wielded } guns that have a wield bonus). Rate of fire, spread, falloff and reloads included; "-" is never.
cmd-ks-gunbalance-ammo-header = Damage one trigger pull does through each armour, before any falloff, all pellets landing.
cmd-ks-gunbalance-mags-header = Magazine prices, in proportion to the damage carried, through { $anchor } = { $price }.
cmd-ks-gunbalance-price-header = Prices from kills a second over the model's ranges and armours, through { $anchor } = { $price }, exponent { $exponent }, rising to { $upper } above { $knee }.
cmd-ks-gunbalance-hint-subcommand = Subcommand
cmd-ks-gunbalance-hint-options = Ids, and option=value pairs
cmd-ks-gunbalance-bad-file = '{ $file }' is not a plain file name.
cmd-ks-gunbalance-skipped = Left out: { $list }
cmd-ks-gunbalance-bad-knee = The knee gun '{ $knee }' has to score above the anchor '{ $anchor }'; use knee=none for a single exponent.
