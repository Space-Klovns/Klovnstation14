# Gun balance tool (`ks_gunbalance`)

A server console command that works out how guns and rounds do against armour at range, and the scrip prices those
numbers support. It exists so a price is a calculation anyone can re-run after a gun or round changes, rather than a guess
nobody can check. Code: `Content.Server/_KS14/GunBalance/` (`KsGunBalanceSystem` the numbers, `KsGunBalanceReport` the tables, `KsGunBalanceOptions` the arguments, `KsGunBalanceCommand` the dispatch). Locale: `Resources/Locale/<culture>/_KS14/gunbalance/`.

## Running it

It needs a game server, not a client. On a headless server, type it into the server's console; as an admin, run it in the
in-game console (`AdminFlags.Debug`). It makes a scratch map, dresses a human in each armour, and deletes both when it is done.

```sh
dotnet run --project Content.Server
```

```
ks_gunbalance guns [ids|all] [filter=text]          what each gun fires, as it comes loaded
ks_gunbalance ttk [ids|all] [ranges=2,5,10]         seconds to bring a target down, per armour and range
ks_gunbalance ammo [cartridge ids]                  damage one trigger pull does through each armour
ks_gunbalance mags <ids>                            magazines and boxes: damage carried, and a price
ks_gunbalance price [ids|all] [exp=2] [exp2=2.2] [knee=Id|none]            a price per gun
```

Options (all optional, `key=value`): `ranges=` tiles; `armor=name:Clothing+Clothing` adds a loadout or replaces one of the same
name (the defaults are `none`, `vest` = the shop's helmet and vest, `bulletproof`); `width=` target width in tiles (0.6);
`semicap=` shots a second a semi-automatic gun is fired at, at most (4); `reload=` seconds (2); `wielded=false` to shoot guns that have a wield bonus unwielded (wielded by default); `dead=true` to death instead of
critical; `anchor=Id:price` (the gun `WeaponPistolMk58` = 700, the magazine `MagazinePistol` = 120); `exp=` price exponent (2); `knee=` a gun (default `WeaponSubMachineGunC20r`) whose score is where the curve bends, and `exp2=` the exponent above it (2.2), so the dearer guns climb faster;
`endurance=` weight of the magazine term (0.5); `save=file.txt` also writes the output under the server's user data,
`ks_gunbalance/`.

## What it models

Everything is read from the live prototypes and the game's own damage code, so nothing here needs updating when a number
in YAML changes.

- **The gun** is spawned and asked for a round (`TakeAmmoEvent`), or, for a magazine-fed gun with an empty chamber, read from
  its magazine. Hitscan and energy weapons are listed as unsupported.
- **Damage** is the projectile's damage times `UniversalProjectileDamageModifier` and the falloff at the range, put through
  `DamageableSystem.PreviewDamage` on a human wearing the armour: species modifiers, flat and percentile resistance and armour
  penetration are all the game's own. Falloff follows `KsProjectileFalloffSystem`'s rule: only if the cvar is on and the gun or
  `klovn.projectile.damage_falloff_everywhere` opts the round in.
- **Spread** follows `SharedGunSystem.GetRecoilAngle`: the cone starts at the gun's minimum, grows by its increase per shot,
  shrinks by its decay over the gap, within its maximum. Held in both hands the gun's wield bonus is applied; with `wielded=false` it is the one-handed
  spread below. A shot's error is anywhere in the cone, so
  the share that lands is how much of the cone overlaps the target. A shell's pellets are spaced evenly across their own cone, as
  the game does.
- **Time to kill** sums the expected damage per shot until it reaches the target's health (critical, 100 by default), the first
  shot at time zero, one every 1 / rate seconds, and a magazine change when the magazine runs dry.

### One-handed spread

A gun with a `GunWieldBonus` can be fired in one hand, less well. Its own `Gun` angles are only the widest it may get; the
one-handed cone is worked out from the *wielded* one (`KsGunSpread.OneHanded`, which the game and this tool both call), so a gun that
is steady in two hands is steadier in one as well:

- the first shot is the wielded minimum plus `oneHandedExtraMin` (6 degrees), or plus `oneHandedSlowExtraMin` (12) for a gun with
  `oneHandedSlowInterval` (0.8 s) or more between shots, which settles too much in between to build up;
- held fire widens to the wielded maximum times `oneHandedMaxScale` (3) plus `oneHandedExtraMax` (30 degrees), and gets there
  `oneHandedShotsToMax` (3) shots after the first, at the gun's own rate;
- it takes `oneHandedRecovery` (3.5 s) to settle again.

All of these are fields of `GunWieldBonus`, which a gun can set in YAML. A gun whose wield bonus is all zero is left as it is.

It is a model of an average shooter: nobody dodges, flinches, takes cover or misses by skill. It compares guns with each
other; it does not predict a fight.

## Prices

`price` scores a gun as `rate * magazineKills^0.5`, where `rate` is the kills a second over a mix of ranges (3, 7, 12, 18 tiles,
weighted .2 .35 .3 .15) and armours (none .4, vest .35, bulletproof .25), and `magazineKills` is the kills a magazine holds over
the same mix. The price is `anchorPrice * (score / anchorScore) ^ exp`, and above the knee gun's score the knee's price times `(score / kneeScore) ^ exp2`, rounded to 10 (50 above 1000). The weights, the
square root and the exponent 2 (which reproduces the Mk58 = 700 and WT550 = 2200 the shop already had) are judgement: they decide how steep the ladder is, not which gun is ahead of which.
`mags` prices a magazine by the damage it carries (a shell's pellets counted as they land), through `MagazinePistol`.

The shop's older prices are the baseline and were kept; the tool prices what was added around them. Armour-piercing boxes are deliberately not priced by it: the extraction mode keeps them steep by decision.
The scrip prices in use are in the private module (`Extraction/fence.yml`); re-run `price` and `mags` after changing a gun, a
round or armour, and update them there.
