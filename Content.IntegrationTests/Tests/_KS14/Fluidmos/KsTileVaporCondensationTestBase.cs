#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Fluidmos;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What the tests of condensing vapor share: reagents that condense, and ways to have them do it.
/// </summary>
public abstract class KsTileVaporCondensationTestBase : KsTileVaporTestBase
{
    [TestPrototypes]
    private const string Reagents = @"
# Nearly all of it condenses at room temperature.
- type: reagent
  id: KsTestCondensingOil
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-nondescript
  boilingPoint: 650
  fluidmos:
    molarMass: 100
    latentHeat: 200

- type: reagent
  id: KsTestCondensingOtherOil
  parent: KsTestCondensingOil

# Its puddles dry up.
- type: reagent
  id: KsTestCondensingDryingOil
  parent: KsTestCondensingOil
  evaporationSpeed: 0.1

# Air at room temperature holds some of it, and a puddle of it boils when hot.
- type: reagent
  id: KsTestCondensingSolvent
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-nondescript
  boilingPoint: 450
  fluidmos:
    molarMass: 50
    latentHeat: 300
  tileEffects:
  - !type:BoilTileEffect
    vapor: true
";

    protected readonly KsFluidReagentKey Oil = new("KsTestCondensingOil", null);
    protected readonly KsFluidReagentKey Solvent = new("KsTestCondensingSolvent", null);
    protected readonly KsFluidReagentKey OtherOil = new("KsTestCondensingOtherOil", null);
    protected readonly KsFluidReagentKey DryingOil = new("KsTestCondensingDryingOil", null);
    protected readonly KsFluidReagentKey BloodyOil = KsFluidReagentKey.From(new ReagentId("KsTestCondensingOil", [new DnaData { DNA = "ACGT" }]));
    protected readonly Vector2i Corner = new(0, 0);

    protected KsTileVaporCondensationSystem Condensation => Pair.Server.System<KsTileVaporCondensationSystem>();

    protected KsFluidReagentProperties Properties(KsFluidReagentKey key)
    {
        Assert.That(Pair.Server.System<KsFluidmosPropertiesSystem>().TryGetProperties(key.Prototype, out var properties));
        return properties!;
    }

    protected float Units(GasMixture? air, KsFluidReagentKey key)
    {
        return Moles(air, key) / Properties(key).MolesPerUnit;
    }

    protected float SaturationMoles(KsFluidReagentKey key, float temperature)
    {
        var properties = Properties(key);
        return KsPhaseMath.SaturationPressure(properties.VaporizationEntropy, properties.BoilingPoint, temperature) *
               Atmospherics.CellVolume / (Atmospherics.R * temperature);
    }

    protected Entity<PuddleComponent>[] Puddles(GridEntity room)
    {
        return Pair.Server.System<PuddleSystem>().TryGetCachedGridPuddles(room.Owner, out var puddles) ? puddles.Values.ToArray() : [];
    }

    protected double PuddleUnits(GridEntity room, KsFluidReagentKey key)
    {
        return Puddles(room).Sum(puddle => puddle.Comp.Solution is { } solution ? (double)(float)solution.Comp.Solution.GetReagentQuantity(key.ToReagentId()) : 0d);
    }

    /// <summary>
    ///     Runs atmos and lets what condensed spill in between.
    /// </summary>
    protected async Task CycleAndSpill(GridEntity room, int cycles)
    {
        for (var i = 0; i < cycles; i += 5)
        {
            await Pair.Server.WaitPost(() => Cycle(room, 5));
            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     <see cref="KsTileVaporTestBase.Cycle"/>, with what is to condense doing so right after each.
    /// </summary>
    protected void CycleAndCondense(GridEntity room, int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Cycle(room, 1);
            CondenseWaiting();
        }
    }

    /// <summary>
    ///     A tick of condensing, or enough of them for every tile of a room.
    /// </summary>
    protected void CondenseWaiting(int ticks = RoomSize * RoomSize)
    {
        for (var i = 0; i < ticks; i++)
        {
            Pair.Server.System<KsTileCondensationSystem>().Update(0f);
        }
    }

    protected void AddUnits(GridEntity room, Vector2i indices, KsFluidReagentKey key, float units)
    {
        Add(room, indices, key, units * Properties(key).MolesPerUnit);
    }
}
