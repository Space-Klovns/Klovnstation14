#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Spreader;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluids;

/// <summary>
///     A puddle on the tile of something airtight, as what a wall-mounted dispenser spills is, doesn't spread through it.
/// </summary>
[TestFixture]
[TestOf(typeof(SpreaderSystem))]
public sealed class KsPuddleBlockedTileTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestBlockedTileReagent
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent

- type: entity
  parent: BaseStructure
  id: KsTestSpreadWall
  components:
  - type: Airtight

- type: entity
  parent: BaseStructure
  id: KsTestSpreadEdge
  components:
  - type: Airtight
    airBlockedDirection:
    - South
";

    private readonly ProtoId<ReagentPrototype> _reagent = "KsTestBlockedTileReagent";
    private readonly EntProtoId _wall = "KsTestSpreadWall";
    private readonly EntProtoId _edge = "KsTestSpreadEdge";

    // Whether an edge and then a wall are on the tile, and the sides that leaves open.
    private static IEnumerable<TestCaseData> Cases()
    {
        Vector2i[] all = [new(0, 1), new(0, -1), new(1, 0), new(-1, 0)];
        yield return new TestCaseData(false, false, all).SetArgDisplayNames("nothing");
        yield return new TestCaseData(false, true, Array.Empty<Vector2i>()).SetArgDisplayNames("wall");
        yield return new TestCaseData(true, false, new Vector2i[] { new(0, 1), new(1, 0), new(-1, 0) }).SetArgDisplayNames("one edge");
        yield return new TestCaseData(true, true, Array.Empty<Vector2i>()).SetArgDisplayNames("edge, then wall");
    }

    [TestCaseSource(nameof(Cases))]
    public async Task SpreadsOnlyWhereItIsOpen(bool edge, bool wall, Vector2i[] open)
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
                    if (x == 0 || y == 0)
                        mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), testMap.Tile.Tile);
                    else
                        mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), Tile.Empty);
                }
            }

            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            if (edge)
                Server.EntMan.SpawnAtPosition(_edge, coordinates);
            if (wall)
                Server.EntMan.SpawnAtPosition(_wall, coordinates);

            Assert.That(Server.System<PuddleSystem>().TrySpillAt(coordinates, new Solution(_reagent.Id, FixedPoint2.New(1000)), out _, sound: false));
        });

        // Several turns of the spreader.
        await Server.WaitRunTicks((int)(SpreaderSystem.SpreadCooldownSeconds * 4 * Server.Timing.TickRate));

        await Server.WaitAssertion(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            var reached = new HashSet<Vector2i>();
            var enumerator = Server.EntMan.EntityQueryEnumerator<PuddleComponent, TransformComponent>();
            while (enumerator.MoveNext(out _, out _, out var transformComponent))
            {
                if (transformComponent.GridUid == testMap.Grid.Owner)
                    reached.Add(mapSystem.CoordinatesToTile(testMap.Grid.Owner, testMap.Grid.Comp, transformComponent.Coordinates));
            }

            Assert.That(reached.Remove(Vector2i.Zero), "The puddle itself is gone.");
            Assert.That(reached, Is.EquivalentTo(open), "The puddle didn't spread where it is open, or did where it is blocked.");
        });
    }
}
