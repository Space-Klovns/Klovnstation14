#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Chemistry.Explosion;
using Content.Server._KS14.Fluids;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Spreader;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluids;

/// <summary>
///     What a wall-mounted container holds spills into the room it faces, whether it is broken or explodes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsWallMountSpillSystem))]
public sealed class KsWallMountSpillTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestWallMountSpillReagent
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
  ksExplosivePower: 1

- type: entity
  parent: BaseStructure
  id: KsTestWallMountSpillWall
  components:
  - type: Airtight

- type: entity
  parent: BaseStructure
  id: KsTestWallMountSpillEdge
  components:
  - type: Airtight
    airBlockedDirection:
    - South

- type: entity
  parent: KsTestWallMountSpillContainer
  id: KsTestWallMountSpillFuelContainer
  components:
  - type: Solution
    solution:
      reagents:
      - ReagentId: WeldingFuel
        Quantity: 200

- type: entity
  parent: [ SolutionTank, SolutionGinormous, BaseWallmountMetallic ]
  id: KsTestWallMountSpillContainer
  components:
  - type: Solution
    solution:
      reagents:
      - ReagentId: KsTestWallMountSpillReagent
        Quantity: 200
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 1
      behaviors:
      - !type:SpillBehavior
        solution: tank
";

    private readonly EntProtoId _wall = "KsTestWallMountSpillWall";
    private readonly EntProtoId _edge = "KsTestWallMountSpillEdge";
    private readonly EntProtoId _container = "KsTestWallMountSpillContainer";
    private readonly EntProtoId _fuelContainer = "KsTestWallMountSpillFuelContainer";

    [Test]
    public async Task SpillsInFrontOfTheWall([Values] bool explodes, [Values(0, 90, 180, 270)] int rotation)
    {
        var reached = await Spill(explodes, Angle.FromDegrees(rotation), _wall, facesWall: false, letSpread: true);
        Assert.That(reached, Is.EquivalentTo(new[] { GetFront(Angle.FromDegrees(rotation)) }), "It didn't spill only in front of the wall.");
    }

    /// <summary>
    ///     With no wall behind it, or something in front too, it spills where it is.
    /// </summary>
    [Test]
    public async Task OtherwiseSpillsWhereItIs([Values] bool explodes, [Values] Surroundings surroundings)
    {
        EntProtoId? blocker = surroundings switch
        {
            Surroundings.Nothing => (EntProtoId?)null,
            Surroundings.WallsBehindAndInFront => _wall,
            Surroundings.EdgeInFront => _edge,
            _ => throw new ArgumentOutOfRangeException(nameof(surroundings)),
        };
        var reached = await Spill(explodes, Angle.Zero, blocker, facesWall: surroundings == Surroundings.WallsBehindAndInFront, letSpread: false);
        Assert.That(reached, Is.EquivalentTo(new[] { Vector2i.Zero }), "It didn't spill where it is.");
    }

    public enum Surroundings
    {
        Nothing,
        WallsBehindAndInFront,
        EdgeInFront,
    }

    /// <summary>
    ///     Exploding fuel burns in the room it spills into, though the wall keeps the explosion itself out of it.
    /// </summary>
    [Test]
    public async Task ExplodingLightsWhatItSpills([Values] bool explodes)
    {
        var testMap = await SpillFrom(_fuelContainer, explodes, Angle.Zero, _wall, facesWall: false);
        var burning = false;
        for (var i = 0; i < Server.Timing.TickRate * 2 && !burning; i++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitPost(() =>
                burning = Server.System<SharedChemicalFireSystem>().GetTileChemicalFires((testMap.Grid.Owner, null), GetFront(Angle.Zero)) is { Fires.Count: > 0 });
        }

        Assert.That(burning, Is.EqualTo(explodes));
    }

    private static Vector2i GetFront(Angle rotation) => rotation.GetCardinalDir().ToIntVec();

    /// <param name="letSpread">Whether to give the puddle time to spread, rather than look at where it lands.</param>
    /// <returns>The tiles with a puddle.</returns>
    private async Task<HashSet<Vector2i>> Spill(bool explodes, Angle rotation, EntProtoId? blocker, bool facesWall, bool letSpread)
    {
        var testMap = await SpillFrom(_container, explodes, rotation, blocker, facesWall);

        // Several turns of the spreader.
        if (letSpread)
            await Server.WaitRunTicks((int)(SpreaderSystem.SpreadCooldownSeconds * 4 * Server.Timing.TickRate));

        var reached = new HashSet<Vector2i>();
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            var enumerator = Server.EntMan.EntityQueryEnumerator<PuddleComponent, TransformComponent>();
            while (enumerator.MoveNext(out _, out _, out var transformComponent))
            {
                if (transformComponent.GridUid == testMap.Grid.Owner)
                    reached.Add(mapSystem.CoordinatesToTile(testMap.Grid.Owner, testMap.Grid.Comp, transformComponent.Coordinates));
            }
        });

        return reached;
    }

    /// <param name="blocker">What is airtight on the container's own tile.</param>
    private async Task<TestMapData> SpillFrom(EntProtoId container, bool explodes, Angle rotation, EntProtoId? blocker, bool facesWall)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // Air for fires to burn in.
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            Server.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);
            Server.EntMan.EnsureComponent<GridAtmosphereComponent>(testMap.Grid.Owner);

            var mapSystem = Server.System<SharedMapSystem>();
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    // Only a cross of floor, so that no side is reached by way of another.
                    mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), x == 0 || y == 0 ? testMap.Tile.Tile : Tile.Empty);
                }
            }

            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            if (blocker is { } blockerId)
                Server.EntMan.SpawnAtPosition(blockerId, coordinates);
            if (facesWall)
                Server.EntMan.SpawnAtPosition(_wall, coordinates.Offset(GetFront(rotation)));

            var containerUid = Server.EntMan.SpawnAtPosition(container, coordinates);
            Server.System<SharedTransformSystem>().SetLocalRotation(containerUid, rotation);

            if (explodes)
                Assert.That(Server.System<KsSolutionExplosionSystem>().TryExplodeSolution(containerUid, "tank"));
            else
                Server.System<DamageableSystem>().ChangeDamage(containerUid, new DamageSpecifier { DamageDict = { ["Blunt"] = 5 } }, ignoreResistances: true);
        });

        return testMap;
    }
}
