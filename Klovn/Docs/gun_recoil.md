# Gun recoil

Two separate things make a gun miss, and they are tuned separately.

- **Push** (`KsAimRecoil`): each round turns the shooter's aim about them, off where their mouse is. It follows a pattern,
  so it can be learned, and the crosshair shows where the aim is, so it can be pulled back by hand. It comes back by
  itself once the trigger is let go.
- **Spread** (`Gun`'s `minAngle`, `maxAngle`, `angleIncrease`, `angleDecay`): where in a cone around the aim a round goes.
  This is chance, and no skill beats it. The crosshair's arms stand as far apart as the cone is wide.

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

The mouse cursor itself can't be moved: the engine gives content no way to. So the cursor is hidden over the game, a
crosshair is drawn at the pushed aim, and the shot is turned by the same amount.

- **The server decides.** A client only ever sends where the mouse is; both sides work the push out from the gun's
  networked state, the chance in it seeded by tick and gun. A modified client can't refuse it, though it could pull back
  by itself.
- **Only a player's own shots are pushed** (`KsSharedPredictedSpawnSystem.InUserPrediction`). NPCs and turrets fire as they
  did. Rounds of a burst the server goes on with are pushed too: the gun keeps the aim as it was sent, and each
  round is pushed from there.
- **The cursor is hidden on the viewport control alone** (`KsAimCrosshairSystem`), so windows, menus and chat keep theirs. A
  player can keep the cursor in the KS14 options (`klovn.gun.crosshair_hides_cursor`).
- **`klovn.gun.aim_recoil_scale`** (server) scales every gun's push; 0 turns it off without a restart.

## The spread

Spread only builds if `angleIncrease` is more than `angleDecay / fireRate`. Rifles lost 6.7° between rounds and gained 5°,
so they were as accurate on full auto as on the first round. `KsAimRecoilPrototypeTest` checks every gun with a push for this.

`ks_gunbalance` models the spread and not the push, as if the shooter pulled back perfectly.

Values: `Resources/Prototypes/_KS14/Entities/Objects/Weapons/Guns/Partials/aim_recoil.yml`.
