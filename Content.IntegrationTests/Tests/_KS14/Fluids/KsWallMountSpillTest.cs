#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Chemistry.Explosion;
using Content.Server._KS14.Fluids;
using Content.Server.Spreader;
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
    private readonly EntProtoId _container = "KsTestWallMountSpillContainer";

    [Test]
    public async Task SpillsInFrontOfTheWall([Values] bool explodes, [Values(0, 90, 180, 270)] int rotation)
    {
        var reached = await Spill(explodes, Angle.FromDegrees(rotation), onWall: true, facesWall: false, letSpread: true);
        Assert.That(reached, Is.EquivalentTo(new[] { GetFront(Angle.FromDegrees(rotation)) }), "It didn't spill only in front of the wall.");
    }

    /// <summary>
    ///     With no wall behind it, or one in front too, it spills where it is.
    /// </summary>
    [Test]
    public async Task OtherwiseSpillsWhereItIs([Values] bool explodes, [Values] bool walledIn)
    {
        var reached = await Spill(explodes, Angle.Zero, onWall: walledIn, facesWall: walledIn, letSpread: false);
        Assert.That(reached, Is.EquivalentTo(new[] { Vector2i.Zero }), "It didn't spill where it is.");
    }

    private static Vector2i GetFront(Angle rotation) => rotation.GetCardinalDir().ToIntVec();

    /// <param name="letSpread">Whether to give the puddle time to spread, rather than look at where it lands.</param>
    /// <returns>The tiles with a puddle.</returns>
    private async Task<HashSet<Vector2i>> Spill(bool explodes, Angle rotation, bool onWall, bool facesWall, bool letSpread)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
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
            if (onWall)
                Server.EntMan.SpawnAtPosition(_wall, coordinates);
            if (facesWall)
                Server.EntMan.SpawnAtPosition(_wall, coordinates.Offset(GetFront(rotation)));

            var containerUid = Server.EntMan.SpawnAtPosition(_container, coordinates);
            Server.System<SharedTransformSystem>().SetLocalRotation(containerUid, rotation);

            if (explodes)
                Assert.That(Server.System<KsSolutionExplosionSystem>().TryExplodeSolution(containerUid, "tank"));
            else
                Server.System<DamageableSystem>().ChangeDamage(containerUid, new DamageSpecifier { DamageDict = { ["Blunt"] = 5 } }, ignoreResistances: true);
        });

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
}
