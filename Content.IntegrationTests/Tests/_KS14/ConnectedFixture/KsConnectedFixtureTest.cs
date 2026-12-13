#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Shared._KS14.ConnectedFixture;
using Content.Shared.Placeable;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.IntegrationTests.Tests._KS14.ConnectedFixture;

/// <summary>
///     A connected fixture stays square to the grid however its entity is turned, and reaches the edge of its tile where
///         another with its key joins it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsConnectedFixtureSystem))]
public sealed class KsConnectedFixtureTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsConnectedFixtureTestTable
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PolygonShape
            vertices:
            - ""-0.25,-0.25""
            - ""0.25,-0.25""
            - ""0.25,0.375""
            - ""-0.25,0.375""
        layer:
        - TableLayer
  - type: KsConnectedFixture
    key: Test
";

    private readonly EntProtoId _table = "KsConnectedFixtureTestTable";
    private static readonly EntProtoId LiveTable = "Table";
    private static readonly EntProtoId LiveCounter = "TableCounterWood";

    private EntityUid _gridUid;

    private async Task<TestMapData> CreateRow(bool initialized = true)
    {
        var testMap = await Pair.CreateTestMap(initialized: initialized);
        _gridUid = testMap.Grid;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(_gridUid);
            for (var x = 0; x <= 3; x++)
                mapSystem.SetTile(_gridUid, gridComponent, new Vector2i(x, 0), testMap.Tile.Tile);
        });

        return testMap;
    }

    private async Task<EntityUid> SpawnAt(float x)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(_table, new EntityCoordinates(_gridUid, x + 0.5f, 0.5f)));
        return uid;
    }

    /// <summary>
    ///     The fixture's bounds in the grid's frame, about its tile's centre, less the skin every polygon has.
    /// </summary>
    private Box2 LocalBounds(EntityUid uid, float x, IEntityManager? entityManager = null)
    {
        return (entityManager ?? SEntMan).System<SharedPhysicsSystem>().GetWorldAABB(uid)
            .Enlarged(-PhysicsConstants.PolygonRadius)
            .Translated(-new Vector2(x + 0.5f, 0.5f));
    }

    private static void AssertBounds(Box2 actual, Box2 expected, string message)
    {
        Assert.That(actual.Left, Is.EqualTo(expected.Left).Within(0.001f), $"{message}: left");
        Assert.That(actual.Bottom, Is.EqualTo(expected.Bottom).Within(0.001f), $"{message}: bottom");
        Assert.That(actual.Right, Is.EqualTo(expected.Right).Within(0.001f), $"{message}: right");
        Assert.That(actual.Top, Is.EqualTo(expected.Top).Within(0.001f), $"{message}: top");
    }

    [Test]
    public async Task TurnedItKeepsItsShapeOnTheGrid()
    {
        await CreateRow();
        var tableUid = await SpawnAt(1);
        await RunTicksSync(5);

        var unturned = new Box2(-0.25f, -0.25f, 0.25f, 0.375f);
        await Server.WaitAssertion(() => AssertBounds(LocalBounds(tableUid, 1), unturned, "alone"));

        await Server.WaitPost(() =>
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(tableUid, Angle.FromDegrees(90)));
        await RunTicksSync(5);

        await Server.WaitAssertion(() => AssertBounds(LocalBounds(tableUid, 1), unturned, "turned, the same on the grid"));
    }

    /// <summary>
    ///     A map being mapped is saved as it is, and a reshaped fixture would be written into every save.
    /// </summary>
    [Test]
    public async Task OnAMapNotYetInitialisedNothingIsReshapedUntilItIs()
    {
        var testMap = await CreateRow(initialized: false);

        var leftUid = await SpawnAt(1);
        var rightUid = await SpawnAt(2);
        await RunTicksSync(5);

        var alone = new Box2(-0.25f, -0.25f, 0.25f, 0.375f);
        await Server.WaitAssertion(() =>
        {
            AssertBounds(LocalBounds(leftUid, 1), alone, "left, map not initialised");
            AssertBounds(LocalBounds(rightUid, 2), alone, "right, map not initialised");
        });

        await Server.WaitPost(() => SEntMan.System<SharedMapSystem>().InitializeMap(testMap.MapId));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            AssertBounds(LocalBounds(leftUid, 1), new Box2(-0.25f, -0.25f, 0.5f, 0.375f), "left, joined at map init");
            AssertBounds(LocalBounds(rightUid, 2), new Box2(-0.5f, -0.25f, 0.25f, 0.375f), "right, joined at map init");
        });
    }

    [Test]
    public async Task TornFromItsTileItGoesBackToItsOwnShape()
    {
        await CreateRow();
        var leftUid = await SpawnAt(1);
        await RunTicksSync(5);
        var rightUid = await SpawnAt(2);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
            AssertBounds(LocalBounds(rightUid, 2), new Box2(-0.5f, -0.25f, 0.25f, 0.375f), "precondition: joined"));

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().Unanchor(rightUid));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            AssertBounds(LocalBounds(rightUid, 2), new Box2(-0.25f, -0.25f, 0.25f, 0.375f), "the loose one is alone again");
            AssertBounds(LocalBounds(leftUid, 1), new Box2(-0.25f, -0.25f, 0.25f, 0.375f), "and so is the one it left");
        });
    }

    [Test]
    public async Task NeighboursJoinAndPartAgain()
    {
        await CreateRow();
        var leftUid = await SpawnAt(1);
        await RunTicksSync(5);
        var rightUid = await SpawnAt(2);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            AssertBounds(LocalBounds(leftUid, 1), new Box2(-0.25f, -0.25f, 0.5f, 0.375f), "the left one reaches right");
            AssertBounds(LocalBounds(rightUid, 2), new Box2(-0.5f, -0.25f, 0.25f, 0.375f), "the right one reaches left");
        });

        // The shape reaches clients through the fixtures' state.
        var clientRightUid = Pair.ToClientUid(rightUid);
        await Client.WaitAssertion(() =>
            AssertBounds(LocalBounds(clientRightUid, 2, CEntMan), new Box2(-0.5f, -0.25f, 0.25f, 0.375f), "the client's right one reaches left"));

        await Server.WaitPost(() => SEntMan.DeleteEntity(rightUid));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
            AssertBounds(LocalBounds(leftUid, 1), new Box2(-0.25f, -0.25f, 0.25f, 0.375f), "alone again"));
    }

    /// <summary>
    ///     A save writes a component where it differs from its prototype: a turned table's reshaped fixture must not.
    /// </summary>
    [Test]
    public async Task ASavedMapCarriesNoReshapedFixtureAndTheLiveOneIsKept()
    {
        var testMap = await CreateRow();
        var tableUid = await SpawnAt(1);
        await RunTicksSync(5);

        await Server.WaitPost(() =>
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(tableUid, Angle.FromDegrees(90)));
        await RunTicksSync(5);

        var unturned = new Box2(-0.25f, -0.25f, 0.25f, 0.375f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LivePolygonDiffersFromPrototype(tableUid), Is.True, "precondition: the turned table is reshaped");
            AssertBounds(LocalBounds(tableUid, 1), unturned, "precondition: and square to the grid");
        });

        HashSet<string>? savedComponents = null;
        await Server.WaitAssertion(() =>
        {
            var (node, _) = SEntMan.System<MapLoaderSystem>().SerializeEntitiesRecursive([testMap.MapUid]);
            savedComponents = SavedComponents(node, _table);
        });

        Assert.That(savedComponents, Is.Not.Null, "the table is in the save");
        Assert.That(savedComponents, Does.Not.Contain("Fixtures"), "no reshaped fixture is saved");

        await Server.WaitAssertion(() =>
        {
            Assert.That(LivePolygonDiffersFromPrototype(tableUid), Is.True, "the live fixture is reshaped again after the save");
            AssertBounds(LocalBounds(tableUid, 1), unturned, "and square to the grid");
        });
    }

    private bool LivePolygonDiffersFromPrototype(EntityUid uid)
    {
        var live = (PolygonShape) SEntMan.GetComponent<FixturesComponent>(uid).Fixtures["fix1"].Shape;
        Assert.That(SProtoMan.Index(_table).TryComp<FixturesComponent>(out var prototypeFixtures, SEntMan.ComponentFactory), Is.True);
        var prototype = (PolygonShape) prototypeFixtures!.Fixtures["fix1"].Shape;
        for (var i = 0; i < prototype.VertexCount; i++)
        {
            if (!live.Vertices[i].EqualsApprox(prototype.Vertices[i], 0.0001))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The names of the components written for the first entity of <paramref name="prototype"/> in a map save.
    /// </summary>
    private static HashSet<string>? SavedComponents(MappingDataNode node, EntProtoId prototype)
    {
        foreach (var group in (SequenceDataNode) node["entities"])
        {
            var groupNode = (MappingDataNode) group;
            if (groupNode["proto"].ToString() != prototype.Id)
                continue;

            var components = new HashSet<string>();
            var entity = (MappingDataNode) ((SequenceDataNode) groupNode["entities"])[0];
            if (entity.TryGet("components", out SequenceDataNode? componentNodes))
            {
                foreach (var component in componentNodes)
                    components.Add(((ValueDataNode) ((MappingDataNode) component)["type"]).Value);
            }

            return components;
        }

        return null;
    }

    [Test]
    public void ThePartialsGiveTablesAndCountersTheirOwnKeys()
    {
        var table = SProtoMan.Index(LiveTable);
        Assert.That(table.TryComp<KsConnectedFixtureComponent>(out var tableComponent, SEntMan.ComponentFactory), Is.True);
        Assert.That(tableComponent!.Key, Is.EqualTo("Table"));
        Assert.That(table.TryComp<PlaceableSurfaceComponent>(out _, SEntMan.ComponentFactory), Is.True,
            "and it has what upstream gave it");

        var counter = SProtoMan.Index(LiveCounter);
        Assert.That(counter.TryComp<KsConnectedFixtureComponent>(out var counterComponent, SEntMan.ComponentFactory), Is.True);
        Assert.That(counterComponent!.Key, Is.EqualTo("Counter"));
    }
}
