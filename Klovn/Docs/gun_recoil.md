# Gun recoil

Three separate things make a gun miss, and they are tuned separately.

- **Push** (`KsAimRecoil`): each round turns the shooter's aim about them, off where their mouse is. It follows a pattern,
  so it can be learned, and the crosshair shows where the aim is, so it can be pulled back by hand. It comes back by
  itself once the trigger is let go.
- **Spread** (`Gun`'s `minAngle`, `maxAngle`, `angleIncrease`, `angleDecay`): where in a cone around the aim a round goes.
  This is chance, and no skill beats it. The crosshair
  grows as firing widens the cone.
- **Moving** (`KsMovementSpread`): widens the cone for as long as the shooter moves, by how fast and which way.

Rifles have a strong push and a narrow cone; submachine guns a lighter push and a wider cone.

## The push

`Content.Shared/_KS14/Weapons/Ranged/AimRecoil/`. In YAML, on the gun:

| Field | What |
| --- | --- |
| `pattern` | Degrees each round of a spray adds, in order, then over again. Positive is counter-clockwise. Keep the sum near 0, so it swings out and back |
| `variance` | How much of each push is chance (0.2: 80% to 120%) |
| `maxOffset` | The furthest the aim goes |
| `recoveryDelay` | How long after the gun could have fired again the aim starts back. Holding the trigger never lets it recover |
| `recoveryTime` | How long it takes to come back |

The mouse cursor itself can't be moved: the engine gives content no way to. So the cursor is hidden over the game, the
ordinary combat mode crosshair is drawn at the pushed aim with a dot in its middle, and the shot is turned by the same amount.

- **The server decides.** A client only ever sends where the mouse is; both sides work the push out from the gun's
  networked state, the chance in it seeded by tick and gun. A modified client can't refuse it, though it could pull back
  by itself.
- **Only a player's own shots are pushed** (`KsSharedPredictedSpawnSystem.InUserPrediction`). NPCs and turrets fire as they
  did. Rounds of a burst the server goes on with are pushed too: the gun keeps the aim as it was sent, and each
  round is pushed from there.
- **The cursor is hidden on the viewport control alone** (`KsAimCrosshairSystem`), so windows, menus and chat keep theirs. A
  player can keep the cursor in the KS14 options (`klovn.gun.crosshair_hides_cursor`).
- **`klovn.gun.aim_recoil_scale`** (server) scales every gun's push; 0 turns it off without a restart.

## The crosshair

`KsAimCrosshairSystem.TryGetSight` says where the crosshair is and how big; whatever goes beside it asks there.

- **The ring turns, its gap doesn't** (`KsGunSightRenderer`, every gun, recoil or not). The held gun's icon sits in the
  lower right, so an arc goes out of sight as it gets there and comes out on the other side. The open bolt sign stays
  still, and so does all of it with reduced motion on. The sprite is upstream's with its wide gap closed
  (`Textures/_KS14/Interface/Misc/crosshair_pointers.rsi`): turning upstream's own showed two gaps.
- **It grows for every gun**, only by the spread that firing has built up (`KsGetBuiltUpSpread`), and by half of what that is
  past the ring. Moving, or holding the gun in one hand, widens the shots without showing here. Only a gun with recoil has the dot and hides the cursor.
- **Combat eyewear counts rounds beside it** (`KsShowAmmoHud`, `Content.Client/_KS14/Weapons/Ranged/AmmoHud/`): security's
  HUDs and glasses in blue; the syndicate's visors, disguised sunglasses and borgs in red. Low is orange, empty blinks. It shows only
  in combat mode, and only for a gun whose rounds the hands' own display counts. Which eyewear:
  `Resources/Prototypes/_KS14/Entities/Clothing/Partials/ammo_hud.yml`.

## The spread

Spread only builds if `angleIncrease` is more than `angleDecay / fireRate`. Rifles lost 6.7° between rounds and gained 5°,
so they were as accurate on full auto as on the first round. `KsAimRecoilPrototypeTest` checks every gun with a push for this.

`ks_gunbalance` models the spread and not the push, as if the shooter pulled back perfectly. Its shooters stand still.

Values: `Resources/Prototypes/_KS14/Entities/Objects/Weapons/Guns/Partials/aim_recoil.yml`.

## Moving

`Content.Shared/_KS14/Weapons/Ranged/MovementSpread/`. In YAML, on the gun:

| Field | What |
| --- | --- |
| `toward` | Degrees added to the cone's width when running straight at what is aimed at |
| `away` | The same, running straight away from it |
| `sideways` | The same, running across. 0 on every gun: dodging is free |
| `fullSpeed` | The speed that gives the full amounts. Half of it gives half, and more gives no more |

- Between two ways it is between their two amounts. To have dodging cost and closing in not, swap the numbers in YAML.
- It is speed over the floor: standing on a flying shuttle is standing.
- Only a player's own shots, as with the push.
- **`klovn.gun.movement_spread_scale`** (server) scales it for every gun; 0 turns it off without a restart.

Values: `Resources/Prototypes/_KS14/Entities/Objects/Weapons/Guns/Partials/movement_spread.yml`.
`KsMovementSpreadPrototypeTest` holds `sideways` at 0, so change it along with them.
