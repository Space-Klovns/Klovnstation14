# Fluidmos: reagents inside atmospherics

This document is for maintainers. It explains how chemistry reagents ride inside atmos mixtures as solid, liquid and
vapor, where each part of that lives in the code, and what holds it together. What the player sees is described in
three guidebook pages, which are the best summary of the intended behaviour. Read them first:

- `Resources/ServerInfo/_KS14/Guidebook/Engineering/LiquidsInPipes.xml`
- `Resources/ServerInfo/_KS14/Guidebook/Engineering/FluidDevices.xml`
- `Resources/ServerInfo/_KS14/Guidebook/Engineering/Refrigeration.xml`

Many sections below start from a guidebook claim and say what makes it true. If you change a mechanic, change the
guidebook page (both `en-US` and `ru-RU`) in the same commit.

## The idea in one paragraph

Upstream pipes carry only gas. Fluidmos lets a `GasMixture` carry reagents too, in a `KsFluidMixture` held on the
mixture. The reagents move with the gas through every existing device. They boil and condense against a real
vapor-pressure curve, freeze and melt at their melting point, and take or give heat when they do. When they reach open
air they leave as puddles (liquid), ice sheets (solid), their linked gas (vapor of a linked reagent) or vapor in the air
(of an unlinked one). **Tile air holds vapor, never liquid or solid.** Puddles are the tile's liquid.

## Design rules

These decide most "why is it like this" questions. Keep them when changing anything.

- **Dry tiles pay nothing, dry pipes pay nothing.** `GasMixture.Fluid` is null unless the mixture holds reagents, and a
  dry mixture costs one null check.
- **No prototype lookups on the hot path.** Reagent properties are resolved once into a table
  (`KsFluidmosPropertiesSystem`), and the constants of the physics are `const`s in `KsFluidmos.cs`, not cvars. What gets
  tuned on a live server has cvars, all in `KsCCVars.Atmos.cs`: vapor in tile air, pump heat, the cook-off spray, and how
  puddles radiate and waste away.
- **One explicit step per update.** The phase step never iterates or recurses within a tick. Every rate is capped so
  it can't overshoot equilibrium, and a single step's latent heat may move the temperature by at most
  `KsFluidmos.MaxPhaseDeltaT`.
- **Energy is conserved.** Every phase change pays or returns its latent heat, and the temperature after a step is
  recomputed from energy, because a phase change also changes the heat capacity.
- **Matter is conserved.** Nothing is lost to rounding. Where a float amount has to become a `FixedPoint2` solution,
  what falls below 0.01u is carried forward (`KsFluidmosTileBufferComponent.Remainder`), not dropped.
- **Game scale, not SI**, except where a real number is load-bearing (below).

## Data model

| Type | File | What it is |
| --- | --- | --- |
| `KsFluidMixture` | `Content.Shared/_KS14/Fluidmos/KsFluidMixture.cs` | The reagents a mixture carries, keyed by `KsFluidReagentKey`. Caches its heat capacity and phase-step state. `.Solutions.cs` moves them to and from solutions, `.Reactions.cs` holds what pipe reactions keep on it. |
| `KsFluidAmount` | `KsFluidAmount.cs` | One reagent's `Solid` (u), `Liquid` (u) and `Vapor` (mol). |
| `KsFluidReagentKey` | `KsFluidReagentKey.cs` | Prototype id plus reagent data, so blood keeps its DNA through a pipe. |
| `GasMixture` partial | `Content.Shared/Atmos/GasMixture.Klovn.Fluid.cs` | `Fluid`, `FluidCapable`, `FreeVolume`, `TransferMoles`, the fluid-aware pressure. |
| `KsFluidmosReagentData` | `KsFluidmosReagentData.cs` | The optional `fluidmos:` block on a reagent prototype. |
| `KsFluidReagentProperties` | `KsFluidReagentProperties.cs` | Resolved per-reagent numbers, built by `KsFluidmosPropertiesSystem`. |
| `KsPhaseMath` | `KsPhaseMath.cs` | Saturation pressure, boiling point at pressure, Hertz–Knudsen flux, moles per unit, default latent heats. |

### Which mixtures hold fluid

Any mixture that isn't immutable takes unlinked vapor. Liquid and solid need `GasMixture.FluidCapable`, which is
**opt-in**, because tile mixtures are reassigned in too many places for an opt-out to be safe. It is set by the owner and is
not saved, so the owner sets it again on every load:

- pipe nets, in `PipeNet.cs` (a `KS14 start` block);
- canisters, portable scrubbers and gas tanks, in `KsFluidmosCapabilitySystem`;
- the nuclear reactor's coolant, in `NuclearReactorSystem.cs`.

Packets split off a capable mixture inherit the flag, and so does `GasMixture.CopyFrom`. Immutable mixtures never hold
fluid. `SharedAtmosphereSystem.Klovn.Fluidmos.cs` has the fluid half of `Merge`: merging liquid or solid into a
mixture that can't hold it asserts in Debug, logs, and drops the fluid. Reaching that
means some route from a device to a tile didn't detach the fluid first, which is a bug.

An internals draw is the one packet that keeps fluid, and only its vapor. `GasTankSystem.RemoveAirOutput` draws with
`includeLiquid: false`, so liquid (and solids, which never move) stay in the tank and don't count in the draw's
denominator: a tank full of liquid gives the same gas per breath as a dry one.

`LungSystem.KsInhaleUnlinkedVapor` moves the breath's vapor into the lung's `KsLungVaporComponent.Pending`, then turns
what makes whole 0.01u of a reagent into reagents in the lung solution before the gas joins `LungComponent.Air`, which
is never fluid-capable. The fraction of a step stays in `Pending` for the next breath, so a tank so dilute that a breath
carries under 0.01u of a reagent still delivers it over many breaths. It takes no more than the lung's solution (100u) has
room for beside the breath's gas, and the rest waits in `Pending` as well: an overfull solution spills everything in
proportion, so thick vapor would choke somebody on good air. Later breaths take in what waits, clean ones too. Whatever is
in `Pending` is lost if the lung is deleted. If the breath holds liquid, the fluid is left on the gas for the merge guard to
report instead of being deleted. After the lungs have metabolized, `LungSystem.KsPassInhaledVaporToBloodstream` moves
what is left of the vapor that breath added (lungs only pass on 0.25u per reagent per breath, and exhaling clears the
lung solution) to the body's bloodstream. What the blood has no room for goes back to `Pending`, so none of it is deleted. The 0.25u lungs pass on
by themselves is upstream's, and is still lost when the blood is full.

**Scale.** Unlinked vapor becomes reagent in physical units, 1u = 1g, so a mole is its molar mass in units (about 46u
for ethanol). A mole of linked gas becomes `BreathMolesToReagentMultiplier` = 1144u. The same moles of unlinked vapor
are therefore about 1/25 of the dose of the gas reagent. That is deliberate for now; revisit it with the metabolism
refactor, which should stop converting gas to reagents. Vapor breathed from a room has a multiplier of its own
(*Vapor in tile air*).

### Linked and unlinked reagents

The guidebook says liquid water boils into water vapor, but ethanol boils into "a vapor that only exists in the pipe".
That is the link:

- **Linked** reagents name an atmos gas (`fluidmos: gas: WaterVapor`). Their vapor *is* that gas's moles in the
  `GasMixture`, so `KsFluidAmount.Vapor` stays 0 for them. Their vapor spreads across tiles as gas, shows in the gas
  table, and condenses back in pipes. Their molar mass comes from the gas.
  Currently linked: Water, Oxygen, Nitrogen, NitrousOxide, Ammonia, CarbonDioxide, Hydrogen, Plasma.
- **Unlinked** reagents keep their vapor in `KsFluidAmount.Vapor` (moles). It leaves a pipe into the air, as vapor still.

**Plasma's critical temperature must stay well below room temperature.** It is linked, so anything colder than that
temperature can condense it: were it above room temperature, plasma canisters and lines on the station would turn to
liquid. It takes methane's phase behaviour (not its atmos heat capacity), and its liquid needs cryogenics. Tritium and
Frezon are unlinked.

### Volume, pressure and full pipes

> Liquid takes up room, so it squeezes the gas sharing the pipe. A pipe that fills right up with liquid [...] its
> pressure shoots up.

- 1u of liquid or solid displaces `LitersPerUnit` (5 mL). `FreeVolume` is what's left to the gas, never below
  `MinFreeVolumeFraction` (2%) of the volume.
- Pressure is gas and unlinked vapor over the free volume, plus a hydraulic term of `HydraulicStiffness` kPa per percent
  overfilled past that floor, capped at `MaxHydraulicPressure`. The cap exists because overfill is unbounded (a deleted
  pipe shrinks its net, a merge never checks capacity), and an infinite pressure becomes NaN in the transfer helpers.
- **A pipe of only liquid is close to a vacuum, but never quite one**: with any liquid, `Pressure` is at least
  `MinLiquidPressure` (0.02 kPa). Upstream's pumps take 0.01 kPa and less for an empty pipe, so they would never draw
  liquid with no gas over it. The floor is here so that no device needs a check of its own. It is flat, not the liquid's
  weight: scaled by how full the pipe is, the last drops would fall under a pump's threshold, and two half-full nets
  would push liquid at each other. The orifice law's own pressures (`KsPressureWithCondensedUnits`) don't have it.
- `TransferMoles` is what a transfer divides by: gas moles, plus unlinked vapor, plus liquid at
  `LiquidPseudoMolesPerUnit` moles per unit. `TotalMoles` stays gas-only, so gas fractions keep their meaning.
- **Solids never move with a transfer.** `RemoveRatio` leaves them behind, which is why "ice in a pipe stays put" and
  pumping from a slurry takes only the liquid. `DivideInto` (pipe net splits) is the exception: the solids are
  physically in those pipes, so each piece gets its volume's share.

## The physics

### One vapor-pressure curve

Every reagent uses Clausius–Clapeyron, anchored at its 1 atm boiling point:

```
Psat(T) = 101.325 kPa * exp(k * (1 - Tb / T))        k = ΔS_vap / R
```

`BoilingPointAt(P)` is its inverse, and is what the guidebook means by "the lower the pressure, the colder it boils".

**`k` and the latent heat are separate numbers. Never derive one from the other.** `k` is a real, per-mole quantity:
Trouton's rule (`DefaultVaporizationEntropy`, 10.6) by default, overridden per reagent by `vaporizationEntropy` for the
known outliers (water 13.1). The latent and fusion heats are game-scale energies per unit (`LatentHeatRatio`,
calibrated to water's 540 J/u from `BoilTileEffect`, and `FusionHeatRatio`, Richards' rule). Deriving `k` from the
game-scale latent heat gives water `k ≈ 3.1` and `Psat(293 K)` near 43 kPa instead of about 2.3, so rooms would hold
twenty times too much humidity.

**The latent heat has one ceiling from the curve.** Clapeyron ties the two together at `k R Tb` a mole. A loop's compression
cost follows the curve and its cooling follows the latent heat, so a reagent above that beats Carnot however fairly its pump
is paid. Below it just means a worse refrigerant, which is why the game-scale numbers can stay: water sits at 0.44 of the
ceiling, ammonia at 0.28. `MaximumLatentHeat` caps the default, which only bites past a molar mass of about 60, so mostly on
reagents with the default 100. What a mole takes is `L + Tb ΔC`, not `L`, since atmos stores `E = C T`. A latent heat written in
YAML is not capped; `KsLatentHeatLimitTests` walks every reagent and fails on one above its ceiling.

Every reagent has `SpecificHeat` 1 J/(K·u). Moles per unit treat 1u as 1 g (`GramsPerUnit`), the convention
`BoilTileEffect` already used, so pipes and puddles turn the same reagent into the same amount of gas. All reagent
temperatures in YAML are kelvin.

### The phase step

`KsFluidmosPhaseSystem.UpdatePhases` runs from `AtmosphereSystem.React`, gated on `FluidCapable`, so every pipe net,
canister and tank gets one step whenever atmos reacts it. For each reagent:

- **Below its boiling point at the mixture's pressure**, it evaporates or condenses at the Hertz–Knudsen rate toward
  saturation, over an interface area of `PipeInterfaceAreaPerLiter`, with `HertzKnudsenAlpha`. This is "a closed pipe
  of water at room temperature keeps its water": it stops once the vapor is saturated.
- **Above it, liquid flashes**, limited only by the heat available, down to that boiling point. That is "a liquid
  warmer than its boiling point boils at once [...] and the pipe settles at the boiling point", and it's what the
  expansion valve relies on.
- **Freezing and melting are energy-limited plateaus at the melting point**, not a statistical fraction. Below its
  melting point a pure substance freezes completely, as fast as its fusion heat can leave. (A Boltzmann "fraction
  frozen" would wrongly put ice in 10 °C water.)
- **A solid with no liquid of its own sublimes.**
- **Below the triple point** (`IsBelowTriplePoint`: the boiling point at the mixture's pressure is under the melting
  point) there is no stable liquid. Solid and vapor convert directly, and any liquid freezes one `MaxPhaseDeltaT` step
  at a time. CO2 at one atmosphere is the case that needs this: dry ice sublimes rather than melting.
- **Linked gases never condense at or above their critical temperature** ("too hot and it can't be liquid at all").
  Tc = 8a / (27 R b), from each gas's van der Waals constants in `Partials/gases.yml`.

A mixture whose last step moved almost nothing is marked settled, and skipped until its temperature, pressure or
composition changes. A dry mixture only wakes if a linked gas in it is past saturation, so steam pumped into a cold
pipe can condense.

### Non-ideal mixing

Raoult's mole fraction is an activity, `x γ`, in the phase step and at radiator walls (`ComputeActivities` in
`KsLiquidMixtureSystem.cs`). A mixture with no non-ideal reagent skips this and does no lookups.

- **Margules.** `ln γ_i = Σ_j A_ij x_j - ½ Σ_j Σ_k A_jk x_j x_k`, with `A(T) = A * 298 / T`, clamped to 2, past which
  the two-suffix model predicts a false liquid split.
- **Where A comes from.** A `ksFluidPairInteraction` for two named reagents, else their `ksFluidMixingFamily` entries,
  else zero. A reagent joins a family with `mixingFamily` in its Fluidmos block. Prefer families: they avoid an N×N table.
- **Immiscible families** form separate liquid phases: `x` is taken within the phase, so each keeps its full vapor
  pressure, which is steam distillation. A reagent in no family dissolves in every phase.
- **Flashing.** A boiling liquid flashes down to its bubble point, where `Σ x_i γ_i Psat_i(T) = P`, by a few Newton steps
  (`KsPhaseMath.BubbleTemperature`). A single reagent still boils at its own `Tb(P)`.

Ethanol and water are fitted to their real azeotrope, about 89 mol% ethanol. Past it the vapor is poorer in ethanol than
the liquid.

#### Freezing-point depression

`Tm' = Tm / (1 - ln(x γ) / k_fus)`, with `k_fus` from the optional `fusionEntropy` (default water's 2.65). `x` counts the
reagent's own solid as if it had melted and `x γ` is floored at 0.1, so ice dropped into a solvent doesn't melt all at
once. That also means a reagent past its depressed point freezes entirely, rather than down to a solubility limit. The
same equation is ideal solubility, which is how wax crystallises out of chilled gas oil; paraffin wax sets a real
`fusionEntropy` of 20 for this.

### Supercritical solvents

> Heat a gas past its critical temperature and squeeze it past its critical pressure [...] it dissolves other reagents
> as a liquid would.

There is still no dense single phase: pressure stays ideal everywhere, and nothing above Tc condenses. What a dense gas
past Tc does instead is **raise the vapor pressure of whatever it surrounds**, which is all supercritical extraction
needs:

- **How dense.** `KsGasThermoSystem.ReducedSolventDensity` sums `KsThrottling.ReducedDensity` over every gas above its
  own Tc (any gas with van der Waals constants, linked or not): `3 b ρ exp(-B ρ)`, with `ρ` the gas's ideal partial
  density and `B = b - a/(RT)` its second virial coefficient, the correction exponent clamped to ±2. That is about its
  density over its real critical density. The virial factor is what keeps it honest: ideal density alone made nitrogen at
  200 bar and room temperature nearly as good a solvent as carbon dioxide just past Tc, when real nitrogen there is thin.
- **How much.** `KsPhaseMath.SupercriticalLogEnhancement`: `ln E = κ · affinity · max(0, δ - 1)`, `κ =
  SupercriticalSolvation` (6), capped at `MaxSupercriticalLogEnhancement` (12). Carbon dioxide at 313 K does nothing
  below about 12 MPa, gives about 6 at 15 MPa and 600 at 20 MPa, and reaches the cap by 25 MPa. Getting there takes a
  volume pump, since a pressure pump stops at 4500 kPa.
- **Where.** `E` multiplies the solute's `x γ Psat` in the phase step's equilibrium and Hertz–Knudsen terms, and in
  `ExchangeAtWall`, where the density comes from line pressure. Without the wall half, a radiator in a supercritical line
  would strip the solute. Not in the bubble point or the flash: dissolving isn't boiling. A reagent below its
  `MinActiveTemperature` still dissolves when `E > 1`.
- **Not for the solvent itself**: a linked reagent past its own Tc gets no enhancement.
- **Selectivity.** `supercriticalAffinity` in a reagent's Fluidmos block (default 1) scales `ln E`. Water sets 0.25, so
  carbon dioxide pulls oil out of water.
- **Dropping out.** Lower the pressure and `E` falls, the vapor is past its new equilibrium, and it condenses at the
  Hertz–Knudsen rate. An extraction loop needs no device of its own: pump, heater, phase separator, expansion valve.

Unlinked reagents have no Tc of their own, and their curve is only bounded by the clamp on the exponent in
`SaturationPressure`.

### Pumps heat, valves chill

`KsTransferThermoSystem` (`Content.Server/_KS14/Atmos/`) is applied to a moved packet before it merges:

- **Compression**: a pump pushing uphill heats the packet adiabatically, with an efficiency
  (`KsCCVars.AtmosPumpEfficiency`). The packet keeps only `AtmosPumpCompressionHeatFraction` (default 0.1) of that
  heat. A device on the grid recovers `AtmosPumpHeatRecovery` (default 0.95) of the rest as electricity. What's left
  goes to the pump's room, or to an immutable heat sink with moles (planet air, lattice). With nothing to shed it into,
  in vacuum, it stays in the packet. Unlinked vapor counts as gas here, with its molar heat capacity standing in for a heat
  capacity ratio, even though it lives in the fluid rather than the gas moles.
- **Throttling**: gas let downhill changes temperature by Joule–Thomson (`KsThrottling`, Shared). It uses the van der
  Waals constants only as a thermal correction. A gas without them is ideal and doesn't change. Tritium's inversion
  temperature is low enough that it warms.

This applies to all of atmos, not only fluid-carrying mixtures.

Every device goes through `Apply`, and `KsPumpHeatSystem` keeps the books, so no device has heat logic of its own.

- **What can't be powered** recovers `KsCCVars.AtmosUnpoweredHeatRecovery` (default 0.95) instead. A filter or mixer has no
  power receiver, and would otherwise heat its room far more than a pump doing the same work. A device that has a receiver
  but no power recovers nothing.
- **The bill.** What the device doesn't recover is what it pays: gas heat plus room heat, divided by the heat scale,
  since `Apply` works in unscaled joules and a device's watts are scaled. Its load is its idle load plus that, up to
  `AtmosPumpMaxLoadMultiplier` times the idle load on top. Past that the work goes unpaid: throughput never changes.
- **Energy, not entropy.** The first law holds. The second doesn't: a powered refrigeration loop can beat Carnot,
  because its room no longer has to take the compressor's heat. This is a deliberate choice for #403, not an oversight:
  recovering only what entropy allows would leave a pump's room at least half the work at 3:1, against 4.5% now. The cycle
  tests run their pumps with `NeedsPower` off, which recovers nothing, so they still check the real balance.
- **Not blinking the APC.** `IsPoweredCalculate` asks for supply to match load, so one shortfall on an APC unpowers
  everything on it. An APC covers a jump of `supplyRampTolerance` and then ramps at `supplyRampRate`. Loads therefore
  climb every tick rather than in steps, and only while the APC's supply is within half its tolerance of its ramp and
  under 80% of its charge rate. A count-based slew limit isn't enough: a dozen pumps out-climb a 500 W/s ramp. Past its
  charge rate, or under a quarter charge, the APC gets its load back. A device that loses power holds idle for 10 s.
- **Saves.** `Load` is a `[DataField]` (`powerLoad`), so a raised load is saved. `KsPumpHeatComponent.IdleLoad` is saved
  with it, and the component stays until the load is back at idle, or each reload would ratchet the idle upward.
- **The readout.** `KsPumpHeatFootnote` reads the networked component, so a window only places it. The numbers are
  smoothed over 5 s, on the load's scale, so gas plus room is what the device is billed.

## Reactions in pipes

`ksFluidReaction` prototypes (`Content.Shared/_KS14/Fluidmos/Reactions/`) run inside fluid mixtures, at a rate, stepped by
`KsFluidReactionSystem` from the top of `UpdatePhases`, so whatever they make settles into its phase the same tick.
Beaker `ReactionPrototype`s never run in pipes, and these never run in beakers. Keep it that way: a refinery
intermediate in an upstream recipe is a way round the refinery, and `KsRefineryReactionTests` rejects one.

- **Rate.** `ξ = n (1 - exp(-k dt))`, where `n` is the reaction units the limiting reactant allows and
  `k = rate * exp(activationTemperature * (1/referenceTemperature - 1/T))`. Exact first order, so it never overshoots.
  An extent too small to leave a product the reagent table would keep isn't run: it waits on the mixture
  (`KsFluidMixture.DeferredExtent`) until it's big enough, so a trace product isn't lost to the table's minimum.
- **Heat.** `enthalpy` is J per unit of reaction, game scale, positive endothermic. One step moves the temperature at
  most `MaxReactionDeltaT` (20 K), counting what it does to the heat capacity as well, so a runaway takes several ticks. Energy is kept as the phase step keeps it, with
  each reagent's offset by phase (fusion heat as liquid, fusion plus latent as vapor), so a reaction that makes vapor
  from liquid pays to boil it, and `enthalpy` is only the chemistry.
- **Linked reagents** react from and into gas moles. Candidates are found from the fluid table, so every reaction
  needs at least one unlinked or condensed reactant. Only a reagent's entry with no extra data takes part.
- **Idle cost.** Candidates are cached on the mixture against the table's `KeysVersion`; a mixture colder than every
  candidate's `minTemp` returns after one comparison. Otherwise at most one step per `StepInterval` (0.5 s).
- **Gates.** `minTemp`/`maxTemp`, `minPartialPressure`, and `catalystReagent` (present, not consumed, such as steam).

A reaction with a `catalyst` runs only from a `KsCatalyticReactor`: an inline pipe vessel with one straight-through node
and a slot for a bed (`KsFluidCatalystComponent`). It steps the bed's reactions on its own pipe net with
`dt * share * activity`, where `share` is `BedVolume / net volume`, capped at 1. It has no chamber or flow setting: pumps
either side set the residence time. The bed also takes up the `poisons` of its `ksFluidCatalyst`, which leave the
mixture and cost it activity.

## Moving liquid through devices

> Pumps push liquid along with the gas. Passive valves, regulators and pressure-controlled valves let liquid through
> by the pressure difference across them, separately from the gas.

- **Pumps and filters** move liquid as part of the packet, through `TransferMoles`.
- **Mixers and TEG circulators** work out their flow from gas and vapor, and sweep along the same share of the liquid
  (`KsRemoveGasShare`). A mixer draws an inlet of only liquid by its pseudo-moles (`KsDrawableMoles`). A flow worked
  out from `MinLiquidPressure` is a share of the gas that pressure would be, or a radiator holding a trace of gas would
  throw all its liquid back and forth.
- **Swept liquid never takes the pressures past where the device meant them to end.** A device works its flow out for gas,
  but the liquid coming along frees room where it leaves and takes it up where it arrives. Unlimited, a radiator between
  a 2000 L net 80% full of liquid and a 200 L one threw the small net's whole contents back and forth every update, from
  nothing to tens of thousands of kPa. `KsSweepLimit` finds, by bisection, the most of the flow that still ends where the
  device's formula aims, or where its gas alone would have ended if that is further. So without liquid nothing changes,
  and a trace of it hardly matters. The limit is in the helpers (`SharedAtmosphereSystem.Klovn.LiquidSweep.cs`), not in
  each device, and a new device calls the one that suits it:
  - `KsRemoveGasShare(source, receiver, moles)` for a flow the pressures drive (radiators, circulators), or
    `KsSweepThatFits` for one worked out as a share (the recycler): the two pressures.
  - `FractionToMaxPressure` for a device that forces its flow (volume pump, filter): the outlet's highest pressure.
  - `KsMixShareThatFits` for the mixers: the same, with one share for both inlets, which keeps their ratio. The molar mixer
    still lets its gas overshoot.
  - `KsForcedShareThatFits` for a device that takes its inlet in whatever the pressures (the nuclear reactor and its
    turbine): what a pump may fill an outlet to, or the pressure the flow comes from if that is more. The turbine leaves the
    rest in its inlet, and makes no power from it. The reactor puts it back after it has cooled the core. A turbine that
    dumps onto its tile isn't limited.

  A pressure pump needs none: it takes liquid by its pseudo-moles, which fill less room than the gas they stand for.
- **A circulator levels hydraulic pressure too.** Its formula goes by moles, which can't see what packed liquid presses
  with, though the difference that starts the flow counts it. `KsHydraulicPressure` is added to the formula, and is zero
  without packed liquid. The radiator works from the pressures themselves, and needs nothing.
- **Passive devices** (passive gate, regulator, pressure-controlled valve, passive vent) move liquid separately, by the
  orifice law, in `KsLiquidFlowSystem.Transfer`: `conductance * √ΔP * dt` units, bisected so the flow can't overshoot
  the pressures it equalises. `DefaultLiquidConductance` gives 100 u/s at 100 kPa. The regulator passes
  `minimumInletPressure`, so it never drains its inlet below its threshold.
- **Radiators** (`HeatExchangerSystem.Klovn.Fluidmos.cs`) take their packet by the gas share, sweeping the same share
  of liquid. Taking it by `TransferMoles` choked liquid-laden nets. They condense and boil the passing packet at line
  pressure (`KsWallCondensationSystem.ExchangeAtWall`), with the latent heat going to their tile, bounded by
  `KsLatentHeatTransferScale` (1/64) of their heat transfer. Unbounded, a condenser condensed at exactly ambient, and
  the chain's pressure drop re-boiled its liquid before the valve.

What forces its flow (pumps, filters, mixers, the injector, the phase separator) draws a pipe of only liquid until it is
empty. What only lets it pass (passive gates, regulators, valves, vents, radiators, circulators) doesn't, against any
pressure: there is nothing to push with. A manual valve joins its nets, so it shares liquid anyway, and a passive vent
lets the room's air in, which then drives the liquid out. A recycler and a radiator still let a little seep into a pipe
under `MinLiquidPressure`, so `KsSweepLimit` counts that pressure for the source. `KsLiquidOnlyDeviceTests` runs each of them.

Every upstream device that touches this carries a `KS14` marker. *Merging upstream*, below, lists them
all.

### The fluid devices

All are in `Content.Server/_KS14/Fluidmos/Devices/`, with prototypes in
`Resources/Prototypes/_KS14/Fluidmos/Entities/devices.yml`. Each comes in the three pipe layers, and the RPD builds it,
apart from the high-rate fluid port (`KsFluidPortAdvanced`), which has the same code and a bigger tank and `rate`. The
fourth device, the catalytic reactor, is under *Reactions in pipes*.

- **Fluid port** (`KsFluidPortSystem`): the only place pipes meet plumbing. Injects its tank's solution into the pipe
  as liquid, or, switched to extract, draws the pipe's liquid into its tank. Liquid only: ice and gas stay. While
  extracting it refuses plumbing input, so a plumbing loop can't feed it its own output.
- **Phase separator** (`KsPhaseSeparatorSystem`): pumps gas and vapor through and liquid out of its side. It needs
  power (`ApcPowerReceiver`). It pumps gas until its outlet is at `targetPressure`, as a pressure pump does, and pushes
  liquid out at `liquidRate` whatever the pressure there. Put a heater ahead of it and it is a still:
  the vapor over a warm mixture is enriched in whatever is most volatile (Raoult's law).
- **Expansion valve** (`KsExpansionValveSystem`, UI in `Content.Client/_KS14/Fluidmos/Devices/`): passes liquid to a
  lower pressure, where the flash in the next phase step chills it to the boiling point there. With no liquid at its
  inlet it passes vapor, so an empty loop still starts. "Hold outlet pressure" opens and closes it to keep the outlet
  at a set pressure. Since the outlet pressure sets the boiling point, that sets the evaporator's temperature.

### Drawing reagents off by hand

> Examine a portable scrubber to see how much can be drawn off it, and use a beaker on it to take some.

`KsReagentTapComponent` (`KsReagentTapSystem`, same folder) does this for any device with air inside, which its own
system hands over through `KsGetTappedMixtureEvent`. Only the portable scrubber has it, through
`Partials/portables.yml`.

- It draws liquid with its reagent data, unlinked vapor, and linked gas turned back into its reagent, in proportion.
  `liquid` and `vapor` switch either off. Ice stays, and so does gas that is no reagent's vapor.
- It acts on `AfterInteractUsingEvent`, so whatever else an item does to the device comes first. It takes only
  containers with a transfer amount, and asks both sides with `SolutionTransferAttemptEvent`, so a sealed one refuses.
- **Condensing in the beaker gives off its latent heat, and none is lost**: the drawn solution and the tile's air warm by
  the same number of degrees. In a room that is a degree or two; in vacuum the solution keeps all of it and comes out
  hot. What is left in the device keeps its temperature.

## Out of the pipe: the device–tile interface

> Whatever leaves a pipe for the room keeps its phase.

Every route from a pipe to a tile goes through `KsFluidmosTileSystem`. **Nothing else may hand a device's fluid to a
tile mixture.**

- **`ReleaseToTile(deviceUid, released)`** detaches the liquid and solid from `released`:
  - gas, linked vapor included, and unlinked vapor stay in it, for the caller to merge into the tile's air. **Vapor goes
    where the gas goes**: with it into space or the sky of a planet, whose air never changes, and nowhere if a wall has no
    air;
  - liquid goes into the device's `KsFluidmosTileBufferComponent` and is spilled as a puddle once there's
    `SpillThresholdUnits` of it;
  - solid becomes an ice sheet;
  - the sub-0.01u remainder is carried in `Remainder` until the next release.

  Buffers are flushed when the device is destroyed or the component alone is removed. A device deleted outright
  takes its buffer with it, as anything deleted takes its contents.
- **`AbsorbFromTile`** is the reverse, for siphoning vents (draining the tile's puddle at `PuddleDrainRate`) and
  scrubbers (taking in real smoke, a grenade's say).
- **Scrubbers** take all the vapor of the air they draw in with their filtered gases, unless `KsScrubAerosols` is off.
  Siphoning vents and scrubbers, and passive vents, take it as part of the air.
- **`QueueSpill`** defers puddle work out of atmos callbacks to the system's `Update`. Its vapor goes into the tile's air
  then, through `KsTileVaporSystem.ReleaseVapor`. What condenses has a queue of its own (*Vapor that condenses*).

**Spills on destruction.** A pipe destroyed by damage spills its share of the net's fluid once
(`KsFluidmosDestructionSystem`, on `DestructionEventArgs`). One that is only broken or unwrenched leaks that share through
`AtmosUnsafeUnanchorSystem.LeakGas` instead. A pipe that is merely *deleted* (by an admin, say) spills nothing, the same as
gas. Canisters, gas tanks and portable scrubbers follow the same rule: a broken one spills what it held, and a deleted one
takes it along.

**Cook-off in pipes** (`KsPipeCookOffSystem`, `KsPipeRuptureSystem`). A pipe net whose fluid holds explosive reagents
(`ksExplosivePower`) and is hotter than the lowest `ksCookOffTemperature` among them rattles some of its pipes with
the jitter effect, then ruptures them. Only the net's fluid counts: liquid, solid and unlinked vapor. Linked gas,
such as plasma gas, is ordinary atmos, so a hot plasma line doesn't blow up.

- **Power per node** (total power ÷ node count) sets the time: `ReferenceSeconds` at `ReferencePowerPerNode`,
  inversely with density, clamped to `MinSeconds`–`MaxSeconds`. Below `MinPowerPerNode` the net is too dilute
  and nothing happens. At `InstantPowerPerNode` and above it ruptures on the first check, without rattling.
- **Total power** sets how many pipes rupture: one per `PowerPerRupture` (half a fuel tank), from one up to every
  node. Bends are picked first, as the weakest link, then the rest at random. The jitter grows as the cook-off
  progresses, and stops if the net cools, runs dry or splits off.
- **Warnings.** The rattling pipes groan (`MetalScrape`) more and more often as it goes on. Halfway, the first one
  "groans under the strain"; at 85% it "bulges, about to burst" (`cookoff.ftl`).
- **The chain.** At full progress, the first bend bursts, then the rest in order of distance from it, `ChainDelay`
  apart. Once started, the chain runs to its end even if the net cools. Each burst sprays `klovn.atmos.pipe_cookoff_spill_fraction` (default 30%) of
  its share of the explosive fluid onto its tile as liquid at the net's temperature, then explodes with an equal
  share of the rest. Hot enough, the spray lights. Starting the chain takes every explosive out of the net,
  so what is left of it doesn't go off again. Destruction spills the rest of each pipe's share of the net as usual.

A sealed net of hot liquid fuel boils, and the latent heat can pull it back below its cook-off point. It has to be
kept hot to go off.

## Vapor in tile air

It gets there from devices, leaks and broken pipes and containers (above), and from puddles of unlinked reagents that boil
(`BoilTileEffect` with `vapor: true`). Fluidmos makes no smoke; smoke is what grenades and smoke machines make, and stays
upstream's.

Unlinked vapor in a tile sits in the `KsFluidMixture` of the tile's `GasMixture`. Whatever moves a whole mixture carries it
along: Monstermos, excited groups evening out, breaches, lockers, disposals, breathing, map saves, grid splits. Only LINDA
doesn't, since it shares gas by gas and lets air of even gas sleep, however uneven its vapor. So vapor has a pass of its
own.

- **`KsTileVaporSystem`** runs after LINDA in the active tiles stage, once per atmos cycle and grid, within atmos's time
  budget. Each reagent moves between two tiles by its own difference over the number of neighbours plus one, and takes
  its heat along.
- **The awake list** (`KsTileVaporComponent`, on the grid) holds the tiles that share or condense. A tile holding vapor is added
  while LINDA has it active and at the moment LINDA lets go of it, so vapor put into calm air doesn't freeze in place. It
  leaves the list once it is even with its neighbours (`klovn.atmos.vapor.settled_ratio`), holds no trace and has nothing to condense. A grid without vapor never gets the component.
  Every list here is a plain one, and the tile itself knows which it is in (`TileAtmosphere.KsVaporLists`), so nothing walks or
  searches a list outside the time budget.
- **A pair shares once per cycle**: `TileAtmosphere.KsVaporCycle` is the cycle the tile last shared in.
- **Fronts.** Less than `klovn.atmos.vapor.minimum_moles` doesn't start a reagent on a tile without it, so clouds end
  instead of thinning out over the station.
- **Traces fade.** Under 0.01u of a reagent on a tile is less than a solution can hold, so nobody could breathe it in. It
  loses 0.01u per `klovn.atmos.vapor.trace_seconds` (60) and keeps its tile awake until it is gone. This is the one
  place matter is given up on purpose. It is slow so that a leak of a little at a time still builds up.
- **Condensing.** Past saturation it becomes a puddle: oils rain out, solvents linger. See *Vapor that condenses* below.
- **Breathing.** A breath is a 5000th of a tile, so `RespiratorSystem.KsBreatheInVapor` draws the vapor of
  `klovn.atmos.vapor.breath_multiplier` (3500) times as much air: 70% of the tile's every 4 seconds, or 17.5% a second against the 10% a second that
  smoke gives. Unlike smoke's, it leaves the air. Lockers and cabins work the same, by their volume. Tanks don't: their
  vapor comes in proportion to their gas. Nobody draws in more than their lungs have room for beside the breath's gas and
  what waits in them (`LungSystem.KsGetRoomForVapor`): the rest stays in the air.
- **Who breathes it.** Only somebody with lungs, while they breathe. Smoke dosed everyone in it; fumes do nothing to mobs
  without lungs, nor to those in crit, who don't inhale.
- **Skin.** Only reagents with `vaporTouchRate` in their `fluidmos:` block (the acids: 0.1, as smoke) act on the skin of
  mobs standing in them: that share a second, used up by it (`KsVaporTouchSystem`), and the rest of the cloud flows back. Internals don't help.
- **Who can tell.** Gas analyzers list the reagents. Air alarms show their moles together as "Fumes", without names
  (`AtmosSensorData.KsVaporMoles`), and raise no alarm for them. NPCs that use internals put
  them on for fumes as they do for smoke, from `NpcInternalsUserComponent.FumesUnits` (0.25u) in the air they breathe.
- **Haze.** Vapor shows as a see-through haze in its reagents' colors, mixed by units. It is thicker the more there is: none up
  to `klovn.atmos.vapor.haze_minimum_units` (0.25u a tile), the faintest right above that, half its thickest at `klovn.atmos.vapor.haze_half_units` (3u) more,
  and never hiding more than `klovn.atmos.vapor.haze_maximum_opacity` (0.7). It blocks nobody's sight, NPCs included, and is dark in
  the dark. See *Showing vapor* below.
- **Tables are reused.** `KsMoveTileAir` moves the vapor of a wind packet through one scratch mixture, and a tile's archive
  keeps its table (`KsCopyFluid`). Otherwise wind over a cloud makes one table per packet.
- **Grid splits.** The tiles that break off a grid bring their whole mixture, linked vapor included, and any gas fire
  (`KsMoveSplitAir`). It is moved, not copied, so the old grid has none left to vent. The new grid's first update makes
  its tiles active, which wakes the vapor.
- **The kill switch** is `klovn.atmos.vapor.enabled`. Off, the pass doesn't run and vapor stays put or goes with the wind. It
  doesn't condense either.
  Its haze goes too. Switched on again, every tile holding vapor wakes, and is seen again.
- **Known limit: vapor doesn't strain windows.** Delta pressure works from gas moles only
  (`AtmosphereSystem.API.cs`), so a window with nothing but vapor pressing on it holds, whatever the analyzer reads.

`ksaddvapor <reagent> <units>` puts vapor into the air of the tile you stand on. It refuses linked reagents, whose vapor
has to be the gas.

### Vapor that condenses

`KsTileVaporCondensationSystem` finds the tiles whose vapor is past saturation, as part of the vapor pass, and
`KsCondensationReaction` those whose linked gas is. Both only queue the tile. `KsTileCondensationSystem` then takes the vapor
out of the air and puts it into the puddle. `KsTileCondensation` is the law, one for both.

- **How much.** At 293 K a tile holds about 350u of ethanol, but only a few units of something that boils at 500 K.
- **How fast.** Hertz–Knudsen over one square metre, about 0.2 to 0.6% of the excess a second. So a thick cloud takes minutes, and
  scrubbers are far quicker. The flux shrinks with the excess and would never use it up, so at least 0.01u goes every 3 s as long as
  that much is past saturation (of linked gas, every atmos cycle). A puddle takes whole hundredths of a unit: they are rounded
  up as often as makes the average right, so the rate doesn't depend on how long a turn is.
- **Turns.** A tile condenses once per `klovn.atmos.vapor.condense_interval` (3 s), for that long at once and all its reagents
  together, and tiles take turns. This is only for cost: the rate stays the same.
- **A few tiles a tick.** Making and changing puddles is what costs, so at most `klovn.atmos.condense_tiles_per_tick` (20) of
  a grid's tiles condense in one tick. The rest wait, and then condense for the time they waited as well, so any cloud keeps
  up. Until its turn a tile's vapor is in its air like any other: a save, a split or a deleted tile in between finds it there.
- **Starting a puddle** takes `klovn.atmos.vapor.condense_minimum_units` (0.25u) past saturation, all reagents together.
  Less stays in the air, too thin to see, and gathers in puddles there already are. Otherwise a cloud thinning out would
  leave a puddle nobody can see on every tile. Linked gas has no such minimum.
- **What dries.** A puddle of a reagent with an `evaporationSpeed` (space lube) dries at that rate, and what dries is gone. So
  it only condenses at twice that rate or more, a few dozen units on a tile. Below that each drop would dry before the next, and use the
  cloud up. It stays in the air instead.
- **Heat.** What condenses leaves at the air's temperature, and its latent heat warms the air, by the scaled heat capacity puddles
  use. That is `BoilTileEffect`'s vapor in reverse. No more condenses than warms the air to the dew point, which matters
  in air of nearly nothing but vapor. All that condenses at once shares that room. The tile is made active, so that atmos spreads the heat.
- **When it stops.** At `SupersaturationMargin` past saturation. A puddle only gives off unlinked vapor by boiling, below
  saturation, so the two leave each other alone in between.
- **Mixtures.** Each reagent goes by its own saturation pressure, not by its share of the puddle (Raoult), as if none of them mixed.
  Reagents that differ only in data, such as two people's blood, count as one. Puddles boil each on its own too, so the two agree. Mixed solvents therefore stay in the air a little longer than in a pipe.
- **Cooling a calm cloud.** Air can cool without atmos noticing: a puddle or ice sheet changing it by under 1 K a step wakes nothing. So a tile
  that leaves the awake list goes on a resting one (`KsTileVaporComponent.Resting`), and still gets its turn to condense, but
  nothing else. That needs no upstream line. Each cycle looks at the next few of that list, so each has its turn about once an
  interval.
- **Where it can't.** Space, a planet's air and walls hold no vapor of their own. Over a tile that a spill would fall through
  (`CanHoldPuddle`), nothing condenses, linked gas included.

### Showing vapor

- **`KsVaporHazeSystem` (server)** works out a haze per tile every `klovn.atmos.vapor.haze_interval` (0.5 s). It looks at the
  tiles the pass handled since the last time (`KsTileVaporComponent.Handled`), and again at every tile that has haze, because
  its vapor can go without waking anything. Where neither the fluid nor its version changed since
  (`TileAtmosphere.KsHazeSource`), the haze stays as it is. A grid without vapor is never looked at.
- **A tile is 16 bits** (`KsVaporHazeTile`): 15 steps of thickness and of red, green and blue. A value has to move three
  quarters of a step to be sent again, so one hovering between two steps isn't. Haze appears right above the minimum, and stays
  until a quarter of that is gone again, for the same reason.
- **`KsVaporHazeSenderSystem` (server)** sends each player the 8 by 8 chunks in PVS range that they don't have as they are
  now, and nothing when there are none. Someone who joins, reconnects or walks up has none, so gets them all.
  It sends the tick after the haze is worked out, as the gas overlay does.
- **Depth.** Haze has a depth no other overlay uses (`WorldSpaceEntitiesZIndex.VaporHaze`), since overlays of one depth are
  drawn in no set order. It covers mobs, furniture and doors, but not shutters, sandbags, potted plants, flames or visible gas.
- **Replays** record the state of `KsVaporHazeComponent`, on the grid. Players get no state, only the messages,
  apart from an empty component change of a few bytes when haze changes. While a replay is paused the haze stands still, so
  what one jumps to shows once it runs again.
- **The client** fades from one update to the next (`KsVaporHazeFade`) and blends from the middle of each tile to the
  middle of the next (`KsVaporHazeMesh`). So haze reaches to the middle of a wall,
  window or closed door, not the room behind it.
- **Edges.** What blocks air blocks haze, and haze never ends in a step. Which tile the thing is on decides where it fades:

  | Beside the haze | What the haze does |
  | --- | --- |
  | Something thin on its own tile, facing out: a directional fan or window, a closed windoor | Fades to nothing within its own tile, from the middle to the edge |
  | The same on the next tile, facing the haze | Fades across the edge, halfway onto the next tile, as if nothing were there |
  | A tile that is filled: by one thing that blocks air on every side, such as a wall, a full window or a closed door, or by several that leave no air | Creeps halfway into it |

  - With haze on both sides, what is held back fades to what the other side has, so two tiles alike have no dip. A
    closed airlock can hold vapor of its own, which fades out within it. Haze doesn't slip through where two walls only touch,
    nor go around a fan that stands alone to show up behind it.
  - It all follows from `AirtightComponent`, so a new entity needs nothing to be set for it. A tiny fan blocks every side of
    its tile, so it counts as filling it.
  - `KsHazeEdgeSystem` (server) works out five bits per tile (`KsHazeEdges`: its four sides, or that it is filled)
    for the 8 by 8 chunks with vapor haze or visible gas and the chunks around those. It looks at a chunk again only after an `AirtightChanged` event in it: a door, a turn, a
    deletion, a grid split. `KsVaporHazeSenderSystem` sends them in the same message as the haze.
  - They cost a small part of what the haze itself does: about a quarter, on a small grid full of rooms. A chunk is sent once to each player near it, and again
    when something in it changes. In component state
    they would go to everyone, and would tell a modified client about every door on the grid.
  - The client's mesh draws a cell in which haze is held back as its four quarters (`KsHazeSplitCell`), which agree on how thick it is
    where they meet. Every other cell is drawn as if there were no edges, unless a wall in it must not show all of its haze.
- **Walls don't tell what is behind them.** With field of view on, haze on something airtight that blocks sight (a wall, a closed solid
  door, a diagonal wall, a docking airlock) shows only as far as an open tile it can have come from is in sight. Or the far half of a wall
  would give away a room that is otherwise black. All other haze always shows, also a closed airlock's own.

  | Where the haze is | What has to be in sight |
  | --- | --- |
  | On a side of it, or a corner | Any open tile that meets it there, hazy or not. A window counts as open |
  | Its own, on a tile that isn't filled | That tile, as with the open half of a diagonal wall, or one its haze goes on to, as with a docking airlock. Then no more shows than there is on it: a trace on the open half doesn't show the thick haze that creeps onto the solid one |

  - A tile is in sight if any of nine points along its two sides nearest the eye is, past the real shapes of the grid's occluders. Every
    line of sight to the tile goes through those sides. The haze comes up over the first 0.35 tiles that the eye is out of the shadow.
    An eye nearer than that to something that blocks sight sees all of it after as little as that distance, so inside a room nothing is missing on the
    walls, however small the mob.
  - `KsHazeSightSystem` (client) knows whether the eye that is being drawn for has field of view, by the engine's own conditions. It is the
    eye of each viewport and pass, not the player's: z-levels below and portals have no field of view, so nothing is hidden there.
    What it finds out about a grid (`KsHazeSight`) is kept for the frame, so vapor and all gases share it.
  - `KsHazeCellSight` puts that together for the walls of a cell, which is then drawn as its quarters.
  - A curtain, a bookshelf or smoke blocks sight but no air, so haze on its tile always shows. It does hide what is behind it.
  - Known limits. Only the haze's own grid is looked at, so haze can show on a wall that is seen through a hole which only a docked
    ship's hull fills. A window at the outer corner of a room can give away a little haze on the walls beside it, seen at a slant. A tile seen
    only through a gap narrower than a quarter of a tile may count as out of sight, and the haze on the wall beside it then ends in a step.
    The same step is there, but fainter, while a tile is only partly come up: the haze beside the wall shows in full, that on the wall doesn't
    yet. Whoever stands still just there keeps seeing it, such as on the far wall of a room looked into through an open door. A shorter way to
    come up makes that rarer and what shows up while walking more abrupt, by as much. An eye right beside a window can miss a little haze on
    the walls around. Seen across the edge of a planet that wraps around, walls on the eye's own side don't hide haze.
  - It is for looks: clients are still sent the haze itself.

- **Thick haze is uneven.** It has soft patches a few tiles wide, denser and thinner, that drift slowly and stand still while
  the game is paused. They set in as haze thickens; thin haze is smooth. This is the client's alone, a shader
  (`vapor_haze.swsl`) over a noise texture that repeats, `cloud_noise.png`.
  - The noise is sampled twice, at sizes that don't fit into each other, so no repeat is seen. It lies over the grid, so it
    turns and moves with it and goes on across chunks.
  - As much is added as taken away, so on average haze hides what it did before, and never more than
    `haze_maximum_opacity`. Haze near that has little room left to vary in, so its shade varies too.
  - `klovn.atmos.vapor.haze_unevenness` (0.5) is how strong it is; at 0 there is no shader. `klovn.atmos.vapor.haze_drift_seconds`
    (180) is how slow. Sizes and thresholds are on the shader's prototype, `KsVaporHaze`.
  - Visible gases stay as they are: they have a texture of their own.

**Visible gases look alike.** On trial: `KsGasHaze` draws plasma, tritium and the like through the same mesh, each with its own
texture and as opaque as the server says, and they stop at the same edges, though those can come up to `klovn.atmos.vapor.haze_interval` after the gas. `klovn.atmos.gas_haze`, on the client, switches back to a square on each tile. Fires,
canisters and the air of a whole map are drawn as before.

**Why not the gas overlay.** `GasTileOverlaySystem` sends one opacity per visible gas and tile, and no color. Carrying haze on it
would take marked lines in the tile's data, its constructor, its comparison and where it is filled in, on the server, and
where it fades and is drawn, on the client. It would also resend temperatures and gases with each change of haze. Our own chunks take
no upstream line, and cost about a third of what two more bytes a tile on the gas overlay would, for one chunk, for somebody
joining and while clouds spread. Once the clouds settle they cost nothing.

## Puddles and ice: the tile's fluid

Tile air holds only gas and vapor. Liquid on a tile is a puddle and solid is an ice sheet. Both exchange with the air through tile
effects and reactions, not through `KsFluidMixture`.

| Guidebook | Mechanism | File |
| --- | --- | --- |
| Water puddles slowly dry into humidity, slower in humid rooms | Hertz–Knudsen at `PuddleHertzKnudsenAlpha`, calibrated to upstream's evaporation rate on a dry tile, toward the tile's partial pressure. Linked reagents skip upstream evaporation. | `SharedPuddleSystem.Evaporation.cs` (KS14 block) |
| In vacuum they boil away | `BoilTileEffect`: boil above the boiling point at the tile's partial pressure, evaporate below it, capped at the dew point | `Content.Shared/_KS14/TileEffects/Effects/BoilTileEffect.cs` |
| Humid air on a cold floor condenses into a puddle, and so do thick fumes | `KsTileCondensation`, past saturation by `SupersaturationMargin` so puddle and air don't trade the same vapor. For fumes see *Vapor that condenses*. For linked gas `KsCondensationReaction`, a gas reaction each; `maximumTemperature` is Tc. It steps by `RealAtmosTime()`, since tile air reacts once a cycle, not once an atmos tick (more often only in a fire) | `Content.Server/_KS14/Fluidmos/KsTileCondensation.cs`, `KsCondensationReaction.cs`, `reactions.yml` |
| A puddle on a freezing floor turns into ice | `FreezeTileEffect`, an energy-limited plateau, into one `KsIceSheet` per tile | `FreezeTileEffect.cs` |
| Ice melts back when warm; in vacuum it sublimes without melting | `KsIceSheetHeatSystem` exchanges heat with its air and its puddle; `KsIceSheetPhaseSystem` melts into the puddle and sublimes into the air capped at the frost point; `KsIceSheetSystem` holds the sheets | `Content.Server/_KS14/Fluidmos/Ice/` |
| Cold liquid boils off into its gas | `KsVaporizeTileReaction` (sprays, e.g. the CO2 extinguisher) and `BoilTileEffect` | `Content.Server/_KS14/TileEffects/KsVaporizeTileReaction.cs` |

**Small puddles.** A solution can't lose less than 0.01u, and a puddle under about 2.7u of water evaporates less than that
in one update even in a dry room. What an update falls short by is carried to the next, per reagent, in
`KsTileEffectCarryComponent` on the puddle, so the puddle dries at the rate the law gives.

- What is carried is a debt, not matter: it is still in the puddle, and takes no heat and adds no gas until it is spent.
- The puddle pays the latent heat of what the current update evaporates, as far as its dew point. The air pays for what was
  carried, never below the dew point either. A tiny puddle that paid for 0.01u at once would freeze.
- It is dropped when evaporation stops (saturated air, a puddle at its dew point, a foam blanket, a sealed tile), when the air
  can't pay, and when the reagent has all gone (frozen, mopped up). Merging keeps the surviving puddle's own; what is
  split off a puddle owes nothing.
- A puddle above its boiling point with too little excess heat to boil off 0.01u evaporates by the same law instead.

Puddles also conduct heat to their neighbours (`PuddleSystem.Klovn.Conduction.cs`). Ice sheets are cached per tile like
puddles.

**Heat with the air.** Puddles, ice sheets, foam blankets and containers with `KsCookOff` all go through
`KsAirHeatExchangeSystem`, by conduction and radiation (`AtmosPuddleEmissivity`, or a blanket's own `Emissivity`):

| Around it | What happens |
| --- | --- |
| Air with moles | Exchanged exactly, and the air changes. A big enough change excites the tile. |
| Immutable air (a map's atmosphere) | A bath: the body heads for its temperature, and the air doesn't change. |
| Vacuum | Radiation alone, to `TCMB`. Check moles first, because space reports a heat capacity. |
| No mixture at all (a sealed tile) | Nothing. This isn't vacuum. |

**Immutable air loses what it's given.** A map's air and vacuum take gas and heat and stay as they were
(`KsTileEffectAtmosSystem.TryAddGas`), so matter and energy are lost to them. This is deliberate: it beats a puddle sitting
there doing nothing. Puddles boil and evaporate, ice sublimes, sprays flash, and foam boils into them. Only a sealed tile, with
no mixture at all, refuses.

- **It pays for latent heat too**, without cooling, if it's warmer than the caller's minimum. Vacuum never is, so vacuum heats
  nothing. Hot planet air boils foam at the full rate.
- **It only ever takes.** Nothing condenses out of it, which would make matter from nothing.
- **It feeds chemfires** that burn what it holds, without running out. Vacuum starves them, by `IsStarved`, not by a check for
  immutability.
- **Below the boiling floor**, a puddle radiating there can cool past the point it could boil, so `FreezeTileEffect` lets it
  freeze. In mutable air, a reagent below its triple point still never freezes.

**Wasting away.** Boiling and evaporating cool a puddle until it stalls, so in vacuum some would lie there for ever.
`KsFluidDissipationSystem` takes some of every puddle and ice sheet each second, whatever it is made of:
`klovn.atmos.puddle_vacuum_dissipation_rate` (5u a second) in air thinner than `klovn.atmos.puddle_vacuum_pressure` (1 kPa),
and `klovn.atmos.puddle_exposed_dissipation_rate` (0.1u) where a map's own air reaches it, as weather would. It leaves as
the reagent's gas if it has one, or is gone. 0 turns either off.

**Simultaneous exchanges split their capacity.** Puddle–neighbour, puddle–air and ice–air/puddle steps all start from
the same temperatures and are applied together. Each one may only work with its share of a body's heat capacity, which
is the capacity divided by the number of contacts the body actually has (`CountHeatContacts`; what's over a puddle
counts unless a foam blanket covers the tile). If each step used the whole capacity, a small hot puddle between
cold neighbours in cold air would be carried past all of them, below absolute zero. That was a real bug, found as a
`HeatContainer` debug assert at about −132 K.

**Heat units.** Tile–puddle exchanges use the air's *scaled* heat capacity against the solution's joules. That is the
established convention throughout the puddle code, not a bug.

## The UI

- **Gas analyzer** (`GasAnalyzerSystem`, `GasAnalyzerWindow.xaml.cs`) lists reagents under the gases in
  `KsFluidListControl` (`Content.Client/_KS14/Fluidmos/`). It is a grid with liquid, solid and vapor columns. Linked
  reagents have no vapor cell, because their vapor is in the gas table, and the column is hidden entirely when every
  reagent is linked. Each row has a bar showing that reagent's share of the total. The data is `KsFluidEntry`, made by `KsFluidmosPropertiesSystem.GetEntries`. With
  `ShowPhasePoints`, which only the analyzer sets, two more columns show where each reagent boils at the mixture's pressure
  and where it melts, or "supercritical" for a linked gas past its Tc. Under the list, a line shows the mixture's
  supercritical solvent strength (`GasMixEntry.KsSolventEnhancement`, from `KsGasThermoSystem.SolventEnhancement`)
  whenever it is above 1, even in a dry pipe.
- **Canister UI** lists neither gas nor fluid, only pressures. The glass window on the canister's sprite
  (`CanisterOverlay`, fed by `GasCanisterOverlayDataSystem`) shows its liquid and ice as bands under the gas.
- **Guidebook calculator** (`KsGuidePhaseCalculatorEmbed`, on the Liquids in Pipes page): boiling point at a pressure,
  vapor pressure at a temperature, melting point and a linked gas's critical point, all from the same `KsPhaseMath` curve
  and property table as the pipes.

## Inseparable groups and the refinery

`KsReagentSeparationSystem.SplitGroup` rounds each member's share up or down at random, weighted so its expected value
is exact, and the shares always add up to what was asked for. Any fixed rounding would be a separator: a trace member
would stay behind through any number of small transfers.

Reagents with `ksInseparableGroup` can't be picked apart by machines. `KsReagentSeparationSystem` moves a selected
member's whole group in proportion: ChemMaster transfer and discard, every plumbing pull (a group passes an outlet if
any member may, and is pulled as one bundle, since plumbing otherwise pulls reagent by reagent, which separates a
mixture by itself), a plumbing reactor's targets and output, the smart fridge, and injector whitelists. Nothing is
refused, so tanks don't strand a mixture and filters don't deadlock. Passive physics is left alone.

The refinery's reagents are pseudo-components by boiling range (`Resources/Prototypes/_KS14/Reagents/Petroleum/`). Every
hydrocarbon stays unlinked, so gas filters can't see it, and has no cook-off value, since refinery nets run far past any
sensible cook-off point. Hydrogen is linked to its own atmos gas, so it can be filtered, pumped into canisters and burned
(`KsHydrogenFireReaction`, 2 H2 + O2 to steam). Hydrogen sulfide is unlinked vapor, and leaves a pipe as inert fumes.
Reactions are in `Resources/Prototypes/_KS14/Fluidmos/Reactions/`; the player's view of the chain is the guidebook's
Oil Refining page. That page and reagent cards draw reactions from their prototypes (`KsGuideFluidReactionEmbed`,
`KsGuideReagentPointsEmbed`), so a new reaction only has to be added to the page, and `KsFluidGuidebookTests` fails until it is.

### The demonstration refinery

`Resources/Maps/_KS14/Grids/refinery.yml` is a working plant (`loadgrid`): crude geyser, three stills, a platinum
reformer, debug power. `KsRefineryGridTests` loads it and runs it. It was generated by a throwaway script that built the
layout on an uninitialised map and saved it, and is the reference for the settings below, each of which took measuring:

- **A separator evacuates its inlet.** Its pump stops only when its *outlet* reaches `targetPressure`. Near vacuum,
  everything boils, even bitumen, so a still needs its vapor metered: a low `targetPressure` and a slow pump just
  after it, so that the outlet stays at target. Inlet pressure then rises to the bubble point.
- **A thermomachine heats what is in the net at that moment**, clamped so it can't overshoot. A net that drains at once
  can't take heat, whatever the heater's power. Keep `liquidRate` below what arrives, so liquid builds up.
- **Pump volumes are multiplied by `atmos.speedup`** (8 by default). The nominal rates in the map are an eighth of the
  real ones.
- **A pump doesn't limit feed**: a net just holds more until the same flow passes. The fluid port's `rate` does.
- **Crude chills itself as it flashes**, and wax will freeze in the feed line without a preheater.

## Adding a reagent

1. Give the reagent a `boilingPoint` and `meltingPoint` in kelvin.
2. Add a `!PartialOnly reagent` entry to `Resources/Prototypes/_KS14/Fluidmos/Partials/reagents.yml` with a `fluidmos:`
   block. Every field is optional:
   - `vaporizationEntropy` (real ΔH_vap / (R Tb), default 10.6);
   - `molarMass` (g/mol, default 100, ignored when linked);
   - `latentHeat` and `fusionHeat` (J/u, default from the ratios);
   - `molesPerUnit`;
   - `gas`, to link it.
3. To link it to a gas:
   - Add the gas's van der Waals `ksVanDerWaalsA`/`ksVanDerWaalsB` in `Partials/gases.yml`, or it is ideal and has no
     Tc.
   - Add a `KsCondensationReaction` gas reaction in `reactions.yml`, with `maximumTemperature` set to 8a / (27 R b).
     `KsCondensationTests` checks every linked gas has one and that it matches.
   - Give the reagent tile effects so its puddles boil and evaporate into the gas (`BoilTileEffect`), and freeze if it
     can (`FreezeTileEffect`).
   - Check every prototype that holds the gas. A canister of a gas that condenses at room temperature now arrives as
     liquid, or as solid for CO2. Fill it with the phase it should hold (`Partials/canisters.yml`), or
     `KsCanisterFillTests` fails on the drift.
4. Before linking, ask whether the gas condenses at station conditions. If it does and the station relies on it as a
   gas, don't link it, or give it a critical temperature well below room temperature (see plasma, above).

## Merging upstream

Every file of upstream or another fork that Fluidmos edits. After a merge, go down the files it touched and check that each
`KS14` marker is still there and still does what the table says. Then build, and run the `_KS14.Fluidmos`, `KsPumpHeatTests`,
`KsTransferThermoTests`, `KsGridSplitTest`, `KsInseparableGroup`, `KsReagentTemperatureUnitsTest`,
`ExtinguishEnergyConservationTest`, `KsAirAlarmFumesTest`, `_KS14.Plumbing` and `DrainTest` tests.

**Test that notices** names the test class that failed when the line was taken out. With a *, the message names the file and
the lost line too; the others only show the broken behaviour.

- "by reading": the test covers it, but the line was never taken out to see.
- "none": the line was taken out and nothing failed, or no test touches the code. A merge can drop it silently, so check it
  by eye.
- "none known", or a part of the second column that isn't mentioned: nobody has tried.

To list the files again (the reagents, `AtmosSensorData.cs` and the hydrogen lists aside), run this. A few classes elsewhere
have an `InitialiseKlovn` of their own.

```sh
git grep -lE 'KsFluid|_ksFluidmos|KsTransferThermo|KsPumpHeat|FluidCapable|includeLiquid|TransferMoles|FreeVolume|KsLiquidCond|KsScrubAerosols|KsCopyFluid|KsMoveVaporTo|ksScrubVapor|KsBreatheInVapor|KsVaporMoles|KsUpdateFumes|KsRemoveGasShare|KsSweepThatFits|KsMixShareThatFits|KsFractionThatFits|KsHydraulicPressure|KsTakeInlet|KsReturnWhatDoesNotFit|KsGasAndVapor|KsDrawableMoles|TileVapor|KsMoveTileAir|\.Fluid\b|UnlinkedVapor|ThroughFluidmos|KsOnReagentsReloaded|InitialiseKlovn|KsGenerateFluid|KsLiquidsInPipes|HeatDevice|[Kk]sReagentSeparation|KsTryDiscardGroup|KsAllowWholeGroups|KsTryDrawAsHaze|BoilingPoint is in Kelvin|units documented' \
  -- 'Content.*' Resources/Prototypes ':!*_KS14/*' ':!*Klovn*' ':!*_KsModule*' ':!*.Ks.*' ':!Content.IntegrationTests/*'
```

Fires (`SparkPuddle` in `ExplosionSystem.Processing.cs`) and the heat that smoke and sprays trade with puddles
(`SmokeSystem.cs`, `VaporSystem.cs`, `SpillIfPuddlePresentTileReaction.cs`) are features of their own, and not listed. Nor are
Evaporin, foam and how far each reagent spreads, which share files with ours, nor pipe nets on a grid without an atmosphere.
Two more are not about fluids but carry them: `Solution.AddReagent` mixes temperatures by exact heat capacity, and
`PlumbingPullSystem.cs` moves reagents with their data and heat.

Air and mixtures:

| File | What ours does there | If it is lost | Test that notices | When upstream changes it, look for |
| --- | --- | --- | --- | --- |
| `Content.Server/Atmos/EntitySystems/AtmosphereSystem.Processing.cs` | `ProcessActiveTiles` ends in `KsProcessTileVapor(ent)` | Vapor in tile air never spreads | `KsTileVaporTests`* | A new last line or an early return in `ProcessActiveTiles`; the call has to be reached whenever the stage finishes |
| `Content.Server/Atmos/EntitySystems/AtmosphereSystem.LINDA.cs` | `RemoveActiveTile` calls `KsWakeTileVapor` | A cloud put into calm air freezes in place | `KsTileVaporTests`* | Another way for a tile to leave `ActiveTiles`; LINDA starting to share `Fluid` |
| `Content.Server/Atmos/EntitySystems/AtmosphereSystem.Monstermos.cs` | `FinalizeEq` moves air with `KsMoveTileAir`; `ExplosivelyDepressurize` cools only a tile with gas (`TotalMoles > 0`) | A vapor table per packet of wind, and vapor on a sleeping tile stays asleep; a breach gives air of only vapor a NaN temperature | `KsTileVaporTests`* | Other `Merge(x, y.Remove(n))` between tiles; other divisions by `TotalMoles` |
| `Content.Server/Atmos/EntitySystems/AtmosphereSystem.GridAtmosphere.cs` | `GridFixTileVacuum` drops the new tile's vapor; `OnGridSplit` calls `KsMoveSplitAir` instead of its own loop | Opening a door copies its neighbours' vapor; what splits off a grid loses its air and vapor | `KsTileVaporTests`*, `KsGridSplitTest` (the split) | Upstream no longer giving the same packet to both sides: then remove our line. Upstream carrying air over with the right tile indices: then drop ours, if it moves the mixture rather than copying it |
| `Content.Shared/Atmos/GasMixture.cs` | `Fluid` in pressure, `Remove`, `RemoveRatio`, `RemoveVolume`, `CopyFrom` (`KsCopyFluid`), `Clear`, `Multiply`, equality and `Clone`; `includeLiquid` | Fluid is lost, doubled or weightless wherever air is split or copied | `KsTileVaporTests`* (`CopyFrom`), `KsTileVaporTests` (`Clear`, `Multiply`, and equality*, by which a map save merges tiles), `KsFluidMixtureTests` (the rest, by reading) | Any new member that copies, scales, compares or empties `Moles` |
| `Content.Shared/Atmos/EntitySystems/SharedAtmosphereSystem.Gases.cs` | `Merge` and heat capacity count fluid; the pressure helpers count vapor and `FreeVolume`; `FractionToMaxPressure` limits swept liquid, so it is no longer static; `RemoveVolumeAtPressure` can leave liquid | Merging destroys fluid and its heat; transfers overshoot or stall in wet pipes | `KsFluidMixtureTests` (by reading), `KsFluidPressureTransferTests` (the helpers), `KsLiquidSweepTests` (swept liquid) | A new merge, heat capacity or pressure helper that reads `TotalMoles` and `Volume` |
| `Content.Server/Atmos/EntitySystems/AtmosphereSystem.Gases.cs` | `React` calls `UpdatePhases`; `DivideInto` shares fluid; `ReleaseGasTo` counts `TransferMoles`, throttles and releases to the tile; `ScrubInto` takes vapor (`KsMoveVaporTo`) and pays compression work | Nothing boils, condenses, freezes or reacts in pipes, canisters or tanks; split pipe nets lose fluid; valves dump it into tile air; no scrubber takes fumes | `KsFluidmosCycleTests` (`UpdatePhases`, by reading; `KsFluidmosPhaseTests` calls it directly, so can't notice), `KsFluidMixtureTests` (`DivideInto`), `KsFluidmosDeviceConservationTests` (the release), `KsTileVaporReleaseTests`* (the vapor) | New arguments or early returns in these methods |
| `Content.Server/Atmos/EntitySystems/AtmosphereSystem.API.cs` | `MergeContainingMixture`, `MergeTileMixture` call `ReleaseToTile` | Whatever merges a device's liquid through them asserts and loses it | `KsDeviceReleaseTests` | New merge helpers that end in tile air |
| `Content.Server/NodeContainer/NodeGroups/PipeNet.cs` | Pipe nets are `FluidCapable` | No pipe holds liquid | `KsFluidmosDeviceTests` (by reading) | A new place that assigns or makes `Air` |

Devices:

| File | What ours does there | If it is lost | Test that notices | When upstream changes it, look for |
| --- | --- | --- | --- | --- |
| `Content.Server/Atmos/EntitySystems/HeatExchangerSystem.cs` | Flow by `FreeVolume` and `KsRemoveGasShare`; `KsExchangePhases` | Radiators don't boil, condense or sweep liquid, or throw it back and forth | `KsRadiatorFluidTests`, `KsLiquidSweepTests` (what the outlet has room for) | The flow or radiation formula |
| `Content.Server/Atmos/EntitySystems/GasTankSystem.cs` | A leak throttles and releases to the tile; breaths leave the liquid | A leaking tank drops its fluid; breaths take liquid | `KsInternalsVaporTests` (breaths), `KsDeviceReleaseTests` (the leak), `KsDeviceTransferHeatTests` (its throttling) | New ways to take air out of a tank |
| `Content.Server/Atmos/EntitySystems/AirFilterSystem.cs` | `OnFilterUpdate` gives up by `TransferMoles` | Vapor without gas in a mech's cabin is thrown away | `KsTileVaporDeviceTests`* | `OnFilterUpdate` returning early after it removed air |
| `Content.Server/Atmos/EntitySystems/GasAnalyzerSystem.cs` | Sends the fluid list and solvent strength | The analyzer shows no liquid or fumes | `KsTileVaporReleaseTests`* (the list). The strength: none | `GasMixEntry` being built elsewhere |
| `Content.Server/Atmos/Monitor/Systems/AtmosMonitoringSystem.cs` | Fills in `KsVaporMoles` | Air alarms show no fumes | `KsTileVaporReleaseTests`* | `AtmosSensorData` being built elsewhere |
| `Content.Shared/Atmos/Monitor/AtmosSensorData.cs` | `partial`, for `KsVaporMoles` | Doesn't compile | the build | The type becoming a record or struct |
| `Content.Server/Atmos/Piping/EntitySystems/AtmosUnsafeUnanchorSystem.cs` | The buffer is `FluidCapable`, throttled and released to the tile | Unwrenching or breaking a wet pipe loses its fluid | `KsFluidmosDeviceTests` (the release) | The buffer's merge |
| `Content.Server/Atmos/Piping/Binary/EntitySystems/GasPressurePumpSystem.cs` | `TransferMoles`, `FreeVolume`, pump work | Pure liquid doesn't pump, a wet outlet overfills, pumping makes no heat | `KsFluidmosMixerTests` (`FreeVolume`), `KsFluidmosPhaseTests` (`FreeVolume`, by reading), `KsDeviceTransferHeatTests` (pump work) | The moles formula |
| `Content.Server/Atmos/Piping/Binary/EntitySystems/GasVolumePumpSystem.cs` | Pump work, `TransferMoles`, leaks to the tile; calls `FractionToMaxPressure` on the instance | Pumping makes no heat; an overclocked pump's leak loses fluid | `KsPumpHeatTests`, `KsFluidmosCycleTests`, `KsDeviceTransferHeatTests` (pump work), `KsDeviceReleaseTests` (the leak), `KsLiquidSweepTests` (the highest pressure) | The leak branch |
| `Content.Server/Atmos/Piping/Binary/EntitySystems/GasPassiveGateSystem.cs` | Throttling, and liquid by the orifice law | Liquid rides with the gas | `KsTransferThermoTests`, `KsDeviceTransferHeatTests` (throttling) | How the transfer is worked out |
| `Content.Server/Atmos/Piping/Binary/EntitySystems/GasPressureRegulatorSystem.cs` | Vapor counted, throttling, liquid by the orifice law | A net packed with liquid or vapor never relieves | `KsTransferThermoTests` (liquid), `KsFluidmosDeviceConservationTests` (vapor), `KsDeviceTransferHeatTests` (throttling) | Threshold logic |
| `Content.Server/Atmos/Piping/Binary/EntitySystems/GasRecyclerSystem.cs` | Throttling; `KsSweepThatFits` | No cooling across it; it packs a small outlet with liquid | `KsDeviceTransferHeatTests` (throttling), `KsLiquidSweepTests` | The removal call |
| `Content.Server/Atmos/Piping/Binary/Components/GasPassiveGateComponent.cs` | `KsLiquidConductance` | Doesn't compile | the build | Fields moving to shared |
| `Content.Shared/Atmos/Piping/Binary/Components/GasPressureRegulatorComponent.cs` | `KsLiquidConductance` | Doesn't compile | the build | As above |
| `Content.Server/Atmos/Piping/Trinary/Components/PressureControlledValveComponent.cs` | `KsLiquidConductance` | Doesn't compile | the build | As above |
| `Content.Server/Atmos/Piping/Trinary/EntitySystems/PressureControlledValveSystem.cs` | Throttling, and liquid by the orifice law | Liquid doesn't cross, or rides with the gas | `KsDeviceTransferHeatTests` | How the transfer is worked out |
| `Content.Server/Atmos/Piping/Trinary/EntitySystems/GasFilterSystem.cs` | Pump work on both outlets; calls `FractionToMaxPressure` on the instance | Filtering makes no heat | `KsDeviceTransferHeatTests`, `KsLiquidSweepTests` (the highest pressure) | The two merges |
| `Content.Server/Atmos/Piping/Trinary/EntitySystems/GasMixerSystem.cs` | `KsDrawableMoles`, `KsRemoveGasShare`, `KsMixShareThatFits`, `FreeVolume`, pump work | Wrong ratios with vapor, an inlet of only liquid isn't drawn, and a flooded outlet, or liquid coming along, overfills | `KsFluidmosMixerTests`, `KsLiquidOnlyDeviceTests`, `KsLiquidSweepTests` (`KsMixShareThatFits`), `KsDeviceTransferHeatTests` (pump work) | The ratio formula |
| `Content.Server/Atmos/Piping/Unary/EntitySystems/GasVentPumpSystem.cs` | `FreeVolume`; releases to the tile; siphoning absorbs puddles; compression heat | Vents lose liquid; siphons leave puddles and overfill | `KsFluidmosMixerTests` (`FreeVolume`), `KsDeviceReleaseTests` (the release and the siphoned puddle), `KsDeviceTransferHeatTests` (compression heat) | The release and siphon branches |
| `Content.Server/Atmos/Piping/Unary/EntitySystems/GasVentScrubberSystem.cs` | `Scrub` gives up by `TransferMoles` and passes `ksScrubVapor` on; draws in smoke; compression heat | Vapor without gas is thrown away; fumes and smoke stay | `KsTileVaporDeviceTests`* (`TransferMoles`), `KsTileVaporReleaseTests`* (`ksScrubVapor`), `KsDeviceReleaseTests` (smoke), `KsDeviceTransferHeatTests` (compression heat) | `Scrub` returning early after it removed air |
| `Content.Server/Atmos/Piping/Unary/EntitySystems/GasPassiveVentSystem.cs` | `KsReleaseLiquid`, by the orifice law; releases to the tile | Liquid stays in or pours out | `KsFluidmosDeviceTests` | The merge of pipe and room |
| `Content.Server/Atmos/Piping/Unary/EntitySystems/GasOutletInjectorSystem.cs` | Releases to the tile; compression heat | The injector loses its fluid | `KsFluidmosDeviceTests` (the release), `KsDeviceTransferHeatTests` (heat) | The merge |
| `Content.Server/Atmos/Piping/Unary/EntitySystems/GasCondenserSystem.cs` | Takes gas only and gives back what it can't convert | It eats vapor and gas | `KsFluidmosDeviceConservationTests` (vapor, and the gas put back when it makes too little; for a gas without a reagent: none, as every gas has one) | The conversion |
| `Content.Server/Atmos/Piping/Unary/EntitySystems/GasCanisterSystem.cs` | Both valves release to the tile; docking keeps fluid (`KsTakeFluidFor`, `KsReturnFluid`) | Canisters lose fluid | `KsFluidmosDeviceConservationTests` | The two valve branches, or `MixContainerWithPipeNet` |
| `Content.Server/Atmos/Piping/Unary/Components/GasVentScrubberComponent.cs` | `KsScrubAerosols` | Doesn't compile | the build | Fields moving to shared |
| `Content.Server/Atmos/Portable/PortableScrubberSystem.cs` | Passes `ksScrubVapor` on, draws in smoke, releases to the tile when broken | Fumes and smoke stay; a broken scrubber loses its fluid | `KsTileVaporReleaseTests`* (`ksScrubVapor`), `KsDeviceReleaseTests` (smoke, and breaking) | `Scrub` and the destruction handler |
| `Content.Server/Atmos/Portable/PortableScrubberComponent.cs` | `KsScrubAerosols` | Doesn't compile | the build | Fields moving to shared |
| `Content.Server/PneumaticCannon/PneumaticCannonSystem.cs` | Releases to the tile | A shot loses the tank's fluid | `KsDeviceReleaseTests` | The merge |
| `Content.Server/Power/Generation/Teg/TegSystem.cs` | Gas and vapor moles, `FreeVolume`, `KsRemoveGasShare`, `KsHydraulicPressure` | The TEG misreads wet loops, packs a small outlet with liquid, and overshoots or stalls against a packed pipe | `KsFluidmosTegTests` | The flow formula |
| `Content.Server/Power/Generator/GasPowerReceiverSystem.cs` | Merges only its own packet, through `MergeIntoAir` | It eats fluid | `KsFluidmosDeviceConservationTests` | The merge |
| `Content.Server/Movement/Systems/JetpackSystem.cs` | Counts vapor, leaves liquid | A jetpack cuts out on vapor and burns its liquid | `KsFluidmosDeviceConservationTests` | The fuel check |
| `Content.Server/_FarHorizons/Power/Generation/NuclearReactor/NuclearReactorSystem.cs` | `FluidCapable` coolant, counted by `TransferMoles`; spills in a meltdown; `KsReturnWhatDoesNotFit` | The reactor loses its coolant, or packs a small outlet with it | `KsFluidmosDeviceConservationTests` (the spill), `KsLiquidSweepTests` (what the outlet has room for) | New places that make `AirContents`; the merge into the outlet |
| `Content.Server/_FarHorizons/Power/Generation/NuclearReactor/ReactorPartSystem.cs` | `MergeIntoAir`, with or without tile air; `TransferMoles` | A melted part loses its coolant | `KsFluidmosDeviceConservationTests` (the merge) | As above |
| `Content.Server/_FarHorizons/Power/Generation/NuclearReactor/TurbineSystem.cs` | `MergeIntoAir`; `KsTakeInlet` | A ruined turbine loses its inlet; a running one packs a small outlet with liquid | `KsFluidmosDeviceConservationTests` (the dump), `KsLiquidSweepTests` (what the outlet has room for) | The dump branch; the removal call |

Breathing, puddles, reagents and interface:

| File | What ours does there | If it is lost | Test that notices | When upstream changes it, look for |
| --- | --- | --- | --- | --- |
| `Content.Server/Body/Systems/RespiratorSystem.cs` | Unlinked vapor goes to the lungs, and what they don't pass on to the blood; `Inhale` calls `KsBreatheInVapor` | Breathed vapor vanishes; fumes in a room do next to nothing | `KsInternalsVaporTests`, `KsTileVaporBreathingTests`* (`KsBreatheInVapor`) | Inhaling moving to another event, or drawing its air elsewhere |
| `Content.Shared/Body/Systems/LungSystem.cs` | `KsAddUnlinkedVaporAsReagents` | Vapor can't be judged toxic | `KsInternalsVaporTests` | `GasToReagent` changing |
| `Content.Shared/Fluids/SharedPuddleSystem.Evaporation.cs` | Skips reagents that evaporate through Fluidmos | Those puddles dry a second time, out of nothing | `KsCondensationTests` (what condenses dries up) | The per-reagent loop |
| `Content.Shared/Fluids/SharedPuddleSystem.cs` | `KsOnReagentsReloaded`, twice: which reagents have tile effects | Puddles never boil, evaporate or freeze | `KsSmallPuddleDryingTests`, but only if both calls go | The prototype reload handler |
| `Content.Server/Fluids/EntitySystems/PuddleSystem.cs` | `InitialiseKlovn`: the puddle tile cache and tile effects | Spills and condensate find no puddle | `KsFluidmosDeviceTests`, `KsCondensationTests` and many more | `Initialize`; other ways to make a puddle |
| `Content.Server/Chemistry/TileReactions/ExtinguishTileReaction.cs` | Water boils off with its latent heat, by kelvin | Extinguishing destroys heat | `ExtinguishEnergyConservationTest` | The heat formula |
| `Content.Shared/Chemistry/Reagent/ReagentPrototype.cs` | `boilingPoint` and `meltingPoint` documented as kelvin | Someone enters Celsius | none, a comment; the values are the next row | Upstream using the fields itself |
| `Resources/Prototypes/Reagents/**.yml` | `boilingPoint` and `meltingPoint` in kelvin | Reagents boil or freeze at the wrong temperature | `KsReagentTemperatureUnitsTest` | New reagents with either field: upstream writes Celsius. The test knows upstream's present numbers. Of a new reagent it misses a boiling point of 274 °C or more, and a melting point above 0 °C that is still below a boiling point in kelvin |
| `Content.Shared/Atmos/Components/GasAnalyzerComponent.cs` | `GasMixEntry` carries the fluid list and solvent strength | Doesn't compile | the build | The record's arguments |
| `Content.Client/Atmos/UI/GasAnalyzerWindow.xaml.cs` | Shows both | The analyzer shows no liquid | none | The window's layout code |
| `Content.Client/Atmos/Monitor/UI/Widgets/SensorInfo.xaml.cs` | The constructor, after the gases, and `ChangeData` call `KsUpdateFumes` | The stock air alarm window shows no fumes, or none until its next reading | `KsAirAlarmFumesTest`* | Readings shown elsewhere than in those two |
| `Content.Client/Atmos/Overlays/GasTileVisibleGasOverlay.cs` | Before the loop over chunks, `KsTryDrawAsHaze` draws the grid's gases as haze, up to its edges. The viewport's eye is handed to the callback for it | Gases are drawn as a square on each tile again, or show on the back of walls | `KsHazeSightTests` | Gases drawn elsewhere than in that callback, or what is handed to it |
| `Content.Client/Atmos/UI/GasFilterWindow.xaml` | `KsPumpHeatFootnote`, and its `xmlns` | The window doesn't say where the heat goes | the build | The window's layout |
| `Content.Client/Atmos/UI/GasMixerWindow.xaml` | `KsPumpHeatFootnote`, and its `xmlns` | The window doesn't say where the heat goes | the build | The window's layout |
| `Content.Client/Atmos/UI/GasPressurePumpWindow.xaml` | `KsPumpHeatFootnote`, and its `xmlns` | The window doesn't say where the heat goes | the build | The window's layout |
| `Content.Client/Atmos/UI/GasVolumePumpWindow.xaml` | `KsPumpHeatFootnote`, and its `xmlns` | The window doesn't say where the heat goes | the build | The window's layout |
| `Content.Client/Atmos/UI/GasFilterBoundUserInterface.cs` | Sets the window's `HeatDevice` | The footnote stays empty | none known (`KsPumpHeatTests` opens the windows without it) | The window being made elsewhere |
| `Content.Client/Atmos/UI/GasMixerBoundUserInteface.cs` | Sets the window's `HeatDevice` | The footnote stays empty | none known (`KsPumpHeatTests` opens the windows without it) | The window being made elsewhere |
| `Content.Client/Atmos/UI/GasPressurePumpBoundUserInterface.cs` | Sets the window's `HeatDevice` | The footnote stays empty | none known (`KsPumpHeatTests` opens the windows without it) | The window being made elsewhere |
| `Content.Client/Atmos/UI/GasVolumePumpBoundUserInterface.cs` | Sets the window's `HeatDevice` | The footnote stays empty | none known (`KsPumpHeatTests` opens the windows without it) | The window being made elsewhere |
| `Content.Client/Guidebook/Controls/GuideReagentEmbed.xaml` | The containers for pipe reactions | Doesn't compile | the build | The card's sections |
| `Content.Client/Guidebook/Controls/GuideReagentEmbed.xaml.cs` | Calls `KsGenerateFluidReactions` | Cards don't show pipe reactions | `KsFluidGuidebookTests` | The order the sections are filled in |
| `Resources/Prototypes/Guidebook/engineering.yml` | Links the Fluidmos pages | The pages can't be reached | none | The Atmospherics entry's children |
| `Resources/Prototypes/_StarLight/Entities/Objects/Tools/tools.yml` | The RPD builds the Fluidmos devices | They can't be built | none | The tool's recipe list |

Plumbing and the tests' own setup:

| File | What ours does there | If it is lost | Test that notices | When upstream changes it, look for |
| --- | --- | --- | --- | --- |
| `Content.Shared/Atmos/EntitySystems/SharedAtmosPipeAppearanceSystem.cs` | `GetNumberOfPipeLayers` goes by `FixedPipeLayers` where there is no `AtmosPipeLayers` | The fluid duct manifold shows a connection on one layer only | `KsPlumbingConnectionSpriteTest` | Another way to count the layers |
| `Resources/Prototypes/_StarLight/RPLD/rpld.yml` | `hasLayers` on each device with layer variants; the recipe for the fluid duct manifold | The RPLD builds on the primary layer whatever the player picked; the manifold can't be built | `KsRpldPipeLayerTests` (both), `RpldLayerPlacementTest` | New recipes for devices with layer variants |
| `Content.Shared/RCD/Systems/RCDSystem.cs` | Liquid pumps go only on an anchored source, one to each, whose own collision doesn't block them. The rest of our edits there are not about fluids | Pumps can't be placed on a geyser, or go anywhere | `KsLiquidPumpTests` (one to each: by reading) | The loop over what is on the tile, and its early returns |
| `Content.IntegrationTests/PoolManager.Cvars.cs` | Puddles don't waste away in vacuum or planet air, unless a test wants it | Test puddles shrink and vanish | `DrainTest`, `KsImmutableAirTests`, `KsIceSheetTests` and many more | The list moving |
| `Content.IntegrationTests/Tests/Chemistry/DrainTest.cs` | Puddles don't radiate in `DrainPuddleTest` | The puddle freezes before it drains | `DrainTest` | |

Inseparable groups and hydrogen gas:

| File | What ours does there | If it is lost | Test that notices | When upstream changes it, look for |
| --- | --- | --- | --- | --- |
| `Content.Server/Chemistry/EntitySystems/ChemMasterSystem.cs` | Transfer and discard take a whole group | A ChemMaster separates crude | `KsInseparableGroupTests` (by reading) | The two transfer branches |
| `Content.Server/_Starlight/Plumbing/EntitySystems/PlumbingPullSystem.cs` | A target or a filter takes a whole group, in proportion (`KsAllowWholeGroups`) | Plumbing separates crude | `KsInseparableGroupTests` (by reading) | Pulling reagent by reagent elsewhere |
| `Content.Server/_Starlight/Plumbing/EntitySystems/PlumbingReactorSystem.cs` | Targets and output keep a group whole | A plumbing reactor separates crude | `KsInseparableGroupTests` (by reading) | How the output is chosen |
| `Content.Server/_Starlight/Plumbing/EntitySystems/PlumbingSmartFridgeSystem.cs` | Dispenses a whole group | The smart fridge separates crude | `KsInseparableGroupTests` (by reading) | How a jug is filled |
| `Content.Shared/Chemistry/EntitySystems/InjectorSystem.cs` | `ExpandToGroups` on the reagent whitelist | A whitelisted injector separates crude | `KsInseparableGroupInjectorTests`* | How the whitelist is used |
| `Content.Shared/Atmos/Atmospherics.cs` | `Gas.Hydrogen`, and the number of gases | Doesn't compile | the build | A new upstream gas taking the same number |
| `Content.Shared/Atmos/Piping/Unary/Components/SharedVentScrubberComponent.cs` | Hydrogen in the default filter | Scrubbers leave hydrogen in the room | `KsDeviceReleaseTests` (both lists) | The default list. `PortableScrubberComponent.cs` has the same line |

Hydrogen is also listed, with the fork's other gases, in `Entities/Structures/Specific/Atmospherics/sensor.yml` and `vox.yml`,
`Entities/Objects/Specific/Mech/mechs.yml` and `Paintables/canister_groups.yml`.

One thing hangs on upstream without a line of ours: `KsHazeEdgeSystem` listens to `AirtightChanged` and reads
`AirtightComponent`. If upstream stops raising it for a change, haze keeps stopping where it did before; `KsHazeEdgeTests`
notices.

Our own code sits next to upstream's in these `partial` files, which never conflict but stop compiling when upstream renames
what they use:

- `Content.Client/Atmos/Monitor/UI/Widgets/SensorInfo.Klovn.Vapor.cs`
- `Content.Client/Atmos/EntitySystems/GasTileOverlaySystem.Klovn.Haze.cs`
- `Content.Client/Guidebook/Controls/GuideReagentEmbed.Klovn.FluidReactions.cs`
- `Content.Client/Guidebook/Controls/GuideReagentReaction.Klovn.Fluid.cs`
- `Content.Server/Atmos/Components/HeatExchangerComponent.Klovn.Fluidmos.cs`
- `Content.Server/Atmos/EntitySystems/AtmosphereSystem.Klovn.Fluidmos.cs`
- `Content.Server/Atmos/EntitySystems/AtmosphereSystem.Klovn.Vapor.cs`
- `Content.Server/Atmos/EntitySystems/HeatExchangerSystem.Klovn.Fluidmos.cs`
- `Content.Server/Atmos/Piping/Unary/EntitySystems/GasCanisterSystem.Klovn.Fluidmos.cs`
- `Content.Server/Body/Systems/RespiratorSystem.Klovn.Vapor.cs`
- `Content.Server/Chemistry/EntitySystems/ChemMasterSystem.Klovn.Separation.cs`
- `Content.Server/Fluids/EntitySystems/PuddleSystem.Klovn.AirHeatExchange.cs`
- `Content.Server/Fluids/EntitySystems/PuddleSystem.Klovn.Conduction.cs`
- `Content.Server/Fluids/EntitySystems/PuddleSystem.Klovn.PuddleTileCache.cs`
- `Content.Server/Fluids/EntitySystems/PuddleSystem.Klovn.TileEffects.cs`
- `Content.Server/_Starlight/Plumbing/EntitySystems/PlumbingPullSystem.Klovn.Separation.cs`
- `Content.Server/_Starlight/Plumbing/EntitySystems/PlumbingReactorSystem.Klovn.Separation.cs`
- `Content.Server/_Starlight/Plumbing/EntitySystems/PlumbingSmartFridgeSystem.Klovn.Separation.cs`
- `Content.Server/_FarHorizons/Power/Generation/NuclearReactor/NuclearReactorSystem.Klovn.LiquidSweep.cs`
- `Content.Server/_FarHorizons/Power/Generation/NuclearReactor/TurbineSystem.Klovn.LiquidSweep.cs`
- `Content.Shared/Atmos/EntitySystems/SharedAtmosphereSystem.Klovn.Fluidmos.cs`
- `Content.Shared/Atmos/EntitySystems/SharedAtmosphereSystem.Klovn.LiquidSweep.cs`
- `Content.Shared/Atmos/GasMixture.Klovn.Fluid.cs`
- `Content.Shared/Atmos/Monitor/AtmosSensorData.Klovn.Vapor.cs`
- `Content.Shared/Atmos/Prototypes/GasPrototype.Klovn.Thermo.cs`
- `Content.Shared/Atmos/TileAtmosphere.Klovn.Vapor.cs`
- `Content.Shared/Body/Systems/LungSystem.Klovn.Fluidmos.cs`
- `Content.Shared/Chemistry/Reagent/ReagentPrototype.Klovn.Fluidmos.cs`
- `Content.Shared/Chemistry/Reagent/ReagentPrototype.Klovn.Separation.cs`
- `Content.Shared/Chemistry/Reagent/ReagentPrototype.Klovn.TileEffects.cs`
- `Content.Shared/Fluids/SharedPuddleSystem.Klovn.Fluidmos.cs`
- `Content.Shared/Fluids/SharedPuddleSystem.Klovn.TileEffects.cs`

## Testing

Tests live in `Content.IntegrationTests/Tests/_KS14/Fluidmos/`, or in the folder next to it that the table names:

| File | Covers |
| --- | --- |
| `KsPhaseMathTests`, `KsFluidMixtureTests`, `KsLatentHeatLimitTests` | The curve, the data type and the ceiling on latent heat |
| `KsFluidmosPhaseTests` | Boiling, condensing, freezing, flash, triple point, critical temperature |
| `KsActivityCoefficientTests`, `KsFreezingPointDepressionTests` | Non-ideal mixing and freezing-point depression |
| `KsFluidReactionTests`, `KsCatalyticReactorTests`, `KsRefineryReactionTests` | Reactions in pipes, beds, the refinery's chain |
| `KsPetroleumTests`, `KsPetroleumProductsTests`, `KsRefineryGridTests`, `Chemistry/KsInseparableGroupTests`, `Chemistry/KsInseparableGroupInjectorTests` | Crude and its cuts, what they are used for, the demonstration refinery, inseparable groups |
| `KsHydrogenGasTests` | Hydrogen boiling into its gas, and burning |
| `KsCondensationTests`, `KsPuddlePhaseTests`, `KsSmallPuddleDryingTests` | Puddles: condensing, boiling, freezing, drying to the last drop |
| `KsIceSheetTests`, `KsIceSheetExposureTests`, `KsIceSheetVisualTests` | Ice sheets, wasting away in vacuum and planet air, how a sheet is drawn |
| `Chemistry/KsReagentTemperatureUnitsTest` | Boiling and melting points in kelvin |
| `KsTileVaporTests`, `KsTileVaporDeviceTests` | Vapor in tile air: spreading, wind, what carries it, the upstream lines it hangs on |
| `KsTileVaporCondensationTests`, `KsTileVaporCondensationLawTests` | Vapor turning into puddles: matter, a few tiles a tick, where it can't, when it starts, stops and wakes; its rate, heat, rounding and what dries |
| `KsTileVaporReleaseTests`, `KsTileVaporBreathingTests`, `Atmos/KsAirAlarmFumesTest` | Vapor let out, scrubbed, breathed, touched, fading and measured |
| `KsVaporHazeTests`, `KsVaporHazeMeshTests` | Who is sent haze and when (PVS on), splits, replays, the kill switch, odd cvars; its depth, colors, fades, drift, noise texture and triangles |
| `KsHazeEdgeTests`, `KsHazeEdgeMeshTests` | Where haze stops: real fans, windoors and walls through to the client's triangles, visible gas, splits, replays; every way it can meet an edge |
| `KsHazeSightTests`, `KsHazeSightMeshTests` | Haze on real walls, diagonal walls either way around, doors, docking airlocks and windows from inside and outside, on a turned grid too, when nothing is hidden, and what both overlays draw for a viewport's eye; that it comes up smoothly and has no step in sight |
| `KsHazeSightNearWallTests`, `KsHazeSightSystemTests` | That nothing is missing in a room for whoever is right at its wall, and an eye in a wall; when anything is hidden at all, and that eyes and grids of one frame are kept apart |
| `KsFluidmosDeviceTests`, `KsFluidmosNewDeviceTests`, `KsFluidPortPlumbingTests` | Device transfers, spills, the three devices |
| `KsFluidPortThermalTests` | The fluid port's heat |
| `KsFluidmosDeviceConservationTests`, `KsFluidmosMixerTests`, `KsFluidmosTegTests`, `KsFluidPressureTransferTests` | Upstream devices neither lose nor make fluid; mixers, vents and pumps in wet pipes; the TEG; the pressure helpers |
| `KsLiquidSweepTests` | Swept liquid neither turns a flow back nor overfills the outlet, through every device that joins two nets |
| `KsDeviceReleaseTests` | What a device lets out into the room or draws from it: liquid, vapor, gas, puddles, smoke, and what scrubbers take |
| `KsDeviceTransferHeatTests` | The devices that pump or pass gas pay their compression work or throttle; liquid through the pressure controlled valve |
| `KsInternalsVaporTests` | Vapor breathed from a tank |
| `KsPipeCookOffTest` | Cook-off, rupture and spray |
| `KsLiquidOnlyDeviceTests` | Every moving device with an inlet of liquid and no gas |
| `KsReagentTapTests` | Drawing off by hand: proportions, data, heat, full and refusing containers, tools |
| `KsRadiatorFluidTests` | Radiator sweep and wall exchange |
| `KsFluidmosCycleTests` | Whole refrigeration loops: ammonia, N2O in space, a Linde nitrogen liquefier, the loop's energy balance |
| `KsCanisterFillTests`, `Atmos/KsRpdPipeLayerTests`, `KsFluidListControlTests` | Canister fills, RPD, the analyzer UI |
| `KsSupercriticalTests` | Supercritical extraction, drop-out, selectivity, the wall, the analyzer readouts, the guidebook calculator |
| `KsFluidGuidebookTests` | Pipe reactions on reagent cards and the Oil Refining page |
| `Atmos/KsAirHeatExchangeTests`, `Atmos/KsImmutableAirTests`, `Atmos/KsTransferThermoTests`, `Atmos/KsPumpHeatTests` | Heat with the air; air that never changes; compression and throttling; pump recovery, load and APC safety |

The cycle tests are what the Refrigeration guidebook page is built from. If one starts failing after a balance pass,
the page probably needs updating too. Each loop uses a **volume pump** as the compressor: a pressure pump has no
displacement limit and drains the suction to a few kPa.

The usual repo rules apply, and they've all mattered here:
- Prove each test red.
- Run in Debug, because the `HeatContainer` temperature assert is how negative-kelvin bugs show up.
- Read the trx, since a failed `GameTest` in a batch can show as `NotExecuted`.

The benchmarks (`KsAtmosStationBenchmark`, `GasReactionBenchmark`, `HeatCapacityBenchmark`) should show no cost worth
measuring on a full station. Rerun them after touching `UpdatePhases`, `Merge` or the heat capacity.

## Out of scope

The original design brief, [fluidmos_plan.md](fluidmos_plan.md), has the full list of planned follow-ups in its
section 7, and the reasoning behind most of the decisions above. The main ones:

- **A real equation of state.** Supercritical gases dissolve things, but pressure is still ideal, so a canister holds
  no more of a dense gas than of a thin one.
- **Henry's law.** Gases don't dissolve in liquids.
- **Finite-volume pipes.** A pipe net is still one well-mixed mixture, so pressure drop along a run of radiators comes
  only from the radiators' own packet handling.
- **Direct heat transfer between two pipe nets.** The guidebook's answer is a small sealed chamber holding both sets of
  radiators.
