#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Elevation;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Shared._KS14.Elevation;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Elevation;

/// <summary>
///     What is put on a surface is on top of it, drawn raised and over it; what is pushed in along the floor, or was there
///         when the surface was built, is under it. On top of a wall something doesn't collide with it, so it can be pulled
///         out, but it can't be pushed along the next wall; a step height walks over low surfaces.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedElevationSystem))]
public sealed class KsElevationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsElevationTestTable
  components:
  - type: Sprite
    drawdepth: Objects
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.45,-0.45,0.45,0.45""
        mask:
        - TableMask
        layer:
        - TableLayer
  - type: KsElevationSurface
    height: 6

- type: entity
  id: KsElevationTestWall
  components:
  - type: Sprite
    drawdepth: Walls
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer
  - type: KsElevationSurface
    height: 8
    solid: true

- type: entity
  id: KsElevationTestSteps
  components:
  - type: Sprite
    drawdepth: Objects
  - type: Transform
    anchored: true
  - type: KsElevationSurface
    height: 6
    steps: true

- type: entity
  parent: KsElevationTestSteps
  id: KsElevationTestSlopedSteps
  components:
  - type: KsElevationSurface
    height: 6
    steps: true
    ramp: true
    rampStart: 0

- type: entity
  id: KsElevationTestItem
  components:
  - type: Item
  - type: Sprite
    drawdepth: Items
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.25,-0.25,0.25,0.25""
        density: 20
        mask:
        - ItemMask

- type: entity
  id: KsElevationTestWalker
  components:
  - type: Climbing
  - type: Sprite
    drawdepth: Mobs
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 100
        mask:
        - MobMask
        layer:
        - MobLayer

- type: entity
  parent: KsElevationTestWalker
  id: KsElevationTestStepper
  components:
  - type: KsStepHeight
    height: 6
";

    private readonly EntProtoId _table = "KsElevationTestTable";
    private readonly EntProtoId _wall = "KsElevationTestWall";
    private readonly EntProtoId _steps = "KsElevationTestSteps";
    private readonly EntProtoId _slopedSteps = "KsElevationTestSlopedSteps";
    private readonly EntProtoId _item = "KsElevationTestItem";
    private readonly EntProtoId _walker = "KsElevationTestWalker";
    private readonly EntProtoId _stepper = "KsElevationTestStepper";

    private EntityUid _gridUid;

    /// <summary>
    ///     A floored row of tiles, x from 0 to 4 at y 0.
    /// </summary>
    private async Task CreateRow()
    {
        var testMap = await Pair.CreateTestMap();
        _gridUid = testMap.Grid;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(_gridUid);
            for (var x = 0; x <= 4; x++)
                mapSystem.SetTile(_gridUid, gridComponent, new Vector2i(x, 0), testMap.Tile.Tile);
        });
    }

    private EntityCoordinates Tile(float x) => new(_gridUid, x + 0.5f, 0.5f);

    private async Task<EntityUid> SpawnAt(EntProtoId prototype, float x)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(prototype, Tile(x)));
        return uid;
    }

    private KsElevationComponent? Elevation(EntityUid uid) => SEntMan.GetComponentOrNull<KsElevationComponent>(uid);

    private bool IsAbove(EntityUid uid, EntityUid surfaceUid) => SEntMan.System<KsSharedElevationSystem>().IsAbove(uid, surfaceUid);

    private bool IsBelow(EntityUid uid, EntityUid surfaceUid) => SEntMan.System<KsSharedElevationSystem>().IsBelow(uid, surfaceUid);

    private float X(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).LocalPosition.X;

    /// <summary>
    ///     Drives <paramref name="uid"/> by physics at <paramref name="velocity"/> for <paramref name="seconds"/>, then stops
    ///         it: the test map has no gravity, so nothing slows it.
    /// </summary>
    private async Task Push(EntityUid uid, Vector2 velocity, float seconds)
    {
        var physicsSystem = SEntMan.System<SharedPhysicsSystem>();
        var ticks = (int) (seconds * SGameTiming.TickRate);
        for (var i = 0; i < ticks; i++)
        {
            await Server.WaitPost(() =>
            {
                physicsSystem.WakeBody(uid);
                physicsSystem.SetLinearVelocity(uid, velocity);
            });
            await RunTicksSync(1);
        }

        await Server.WaitPost(() => physicsSystem.SetLinearVelocity(uid, Vector2.Zero));
        await RunTicksSync(1);
    }

    [Test]
    public async Task PutOnASurfaceIsOnTopOfItAndDrawnRaised()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var itemUid = await SpawnAt(_item, 1);
        await RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAbove(itemUid, tableUid), Is.True, "spawned on the table, it is on top of it");
            Assert.That(Elevation(itemUid)!.Height, Is.EqualTo(6f), "as high as the table");
        });

        await Client.WaitAssertion(() =>
        {
            var clientItemUid = ToClientUid(itemUid);
            var spriteComponent = CComp<SpriteComponent>(clientItemUid);
            Assert.That(CEntMan.HasComponent<KsElevationLiftComponent>(clientItemUid), Is.True, "the client lifts it");
            Assert.That(spriteComponent.Offset.Y, Is.EqualTo(6f / 32f).Within(0.01f), "drawn six pixels up");
            Assert.That(spriteComponent.Offset.X, Is.EqualTo(0f).Within(0.01f), "straight up the screen");
        });
    }

    [Test]
    public async Task TeleportedOntoASurfaceIsOnTopOfIt()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var itemUid = await SpawnAt(_item, 0);
        await RunTicksSync(5);

        // As placing an item on a table does: dropped at the user's feet, then moved onto the table, same parent.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(itemUid, Tile(1)));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
            Assert.That(IsAbove(itemUid, tableUid), Is.True, "put onto the table, it is on top of it"));
    }

    [Test]
    public async Task SlidAlongTheFloorGoesUnderASurface()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var itemUid = await SpawnAt(_item, 0);
        await RunTicksSync(5);

        await Push(itemUid, new Vector2(2f, 0f), 0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(itemUid), Is.GreaterThan(1f), "precondition: pushed onto the table's tile");
            Assert.That(IsBelow(itemUid, tableUid), Is.True, "pushed in along the floor, it is under the table");
            Assert.That(IsAbove(itemUid, tableUid), Is.False, "and not on top of it");
        });

        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var itemDepth = CComp<SpriteComponent>(ToClientUid(itemUid)).DrawDepth;
            var tableDepth = CComp<SpriteComponent>(ToClientUid(tableUid)).DrawDepth;
            Assert.That(itemDepth, Is.LessThan(tableDepth), "drawn under the table");
        });
    }

    [Test]
    public async Task SurfaceBuiltOverSomethingIsOverIt()
    {
        await CreateRow();
        var itemUid = await SpawnAt(_item, 1);
        await RunTicksSync(5);
        var tableUid = await SpawnAt(_table, 1);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsBelow(itemUid, tableUid), Is.True, "the table built over the item is over it");
            Assert.That(IsAbove(itemUid, tableUid), Is.False, "the item isn't on top of it");
        });
    }

    [Test]
    public async Task SolidSurfaceBuiltOverSomethingHasItOnTop()
    {
        await CreateRow();
        var itemUid = await SpawnAt(_item, 1);
        await RunTicksSync(5);
        var wallUid = await SpawnAt(_wall, 1);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
            Assert.That(IsAbove(itemUid, wallUid), Is.True, "nothing is under a wall: the item is up on it"));
    }

    [Test]
    public async Task SlidFromOneSurfaceOntoTheNextStaysOnTop()
    {
        await CreateRow();
        var firstUid = await SpawnAt(_table, 1);
        var secondUid = await SpawnAt(_table, 2);
        var itemUid = await SpawnAt(_item, 1);
        await RunTicksSync(5);
        Assert.That(IsAbove(itemUid, firstUid), Is.True, "precondition: on the first table");

        await Push(itemUid, new Vector2(2f, 0f), 0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(itemUid), Is.GreaterThan(2f), "precondition: pushed onto the second table's tile");
            Assert.That(IsAbove(itemUid, secondUid), Is.True, "slid across at the same height, on top of the second");
            Assert.That(IsAbove(itemUid, firstUid), Is.False, "and no longer on the first");
        });
    }

    [Test]
    public async Task OffTheSurfaceIsNoLongerRaised()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var itemUid = await SpawnAt(_item, 1);
        await RunSeconds(0.5f);

        await Push(itemUid, new Vector2(-2f, 0f), 0.5f);
        await RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(itemUid), Is.LessThan(1f), "precondition: pushed off the table");
            Assert.That(IsAbove(itemUid, tableUid), Is.False, "no longer on top of it");
        });

        await Client.WaitAssertion(() =>
        {
            var clientItemUid = ToClientUid(itemUid);
            Assert.That(CEntMan.HasComponent<KsElevationLiftComponent>(clientItemUid), Is.False, "eased down");
            Assert.That(CComp<SpriteComponent>(clientItemUid).Offset, Is.EqualTo(Vector2.Zero), "its own offset back");
        });
    }

    [Test]
    public async Task SurfaceRemovedFromUnderneathLowersIt()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var itemUid = await SpawnAt(_item, 1);
        await RunTicksSync(5);
        Assert.That(IsAbove(itemUid, tableUid), Is.True, "precondition: on the table");

        await Server.WaitPost(() => SEntMan.DeleteEntity(tableUid));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Elevation(itemUid)!.Above, Is.Empty, "on top of nothing now");
            Assert.That(Elevation(itemUid)!.Height, Is.Zero);
        });
    }

    /// <summary>
    ///     Something stuck in a wall has no contact with it, so it can be pulled out; pushed on into the next wall, that
    ///         one stops it.
    /// </summary>
    [Test]
    public async Task OnTopOfAWallItCanLeaveItButNotWalkAlongWalls()
    {
        await CreateRow();
        var wallUid = await SpawnAt(_wall, 1);
        var nextWallUid = await SpawnAt(_wall, 2);
        var itemUid = await SpawnAt(_item, 1);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAbove(itemUid, wallUid), Is.True, "spawned in the wall, it is on top of it");
            var touchingWall = SEntMan.GetComponent<FixturesComponent>(itemUid).Fixtures.Values
                .SelectMany(fixture => fixture.Contacts.Values)
                .Any(contact => contact.IsTouching && contact.Hard && contact.OtherEnt(itemUid) == wallUid);
            Assert.That(touchingWall, Is.False, "no hard contact with the wall it is on");
        });

        await Push(itemUid, new Vector2(2f, 0f), 1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(itemUid), Is.LessThan(2f), "the next wall stops it");
            Assert.That(IsAbove(itemUid, nextWallUid), Is.False, "it isn't on top of the next wall");
        });

        await Push(itemUid, new Vector2(-2f, 0f), 1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(itemUid), Is.LessThan(1f), "pulled out of the wall, onto the floor");
            Assert.That(IsAbove(itemUid, wallUid), Is.False, "and off it");
        });
    }

    [Test]
    public async Task StepHeightWalksOverALowSurface()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var stepperUid = await SpawnAt(_stepper, 0);
        await RunTicksSync(5);

        await Push(stepperUid, new Vector2(2f, 0f), 0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(stepperUid), Is.GreaterThan(1f), "walked onto the table's tile");
            Assert.That(IsAbove(stepperUid, tableUid), Is.True, "stepped up onto it");
        });
    }

    [Test]
    public async Task WithoutStepHeightALowSurfaceStopsIt()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var walkerUid = await SpawnAt(_walker, 0);
        await RunTicksSync(5);

        await Push(walkerUid, new Vector2(2f, 0f), 0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(walkerUid), Is.LessThan(1f), "the table stops it");
            Assert.That(IsAbove(walkerUid, tableUid), Is.False);
            Assert.That(IsBelow(walkerUid, tableUid), Is.False, "a climber is never under anything");
        });
    }

    /// <summary>
    ///     Walked onto steps, something is as high as a table beside them, walks onto it and along it, and steps off its
    ///         far side onto the floor. Without the steps the table stops it
    ///         (<see cref="WithoutStepHeightALowSurfaceStopsIt"/>).
    /// </summary>
    [Test]
    public async Task StepsLeadOntoATableAndOffItAgain()
    {
        await CreateRow();
        var stepsUid = await SpawnAt(_steps, 1);
        var tableUid = await SpawnAt(_table, 2);
        var walkerUid = await SpawnAt(_walker, 0);
        await RunTicksSync(5);

        var east = new Vector2(2f, 0f);

        await PushUntil(walkerUid, east, () => X(walkerUid) > 1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAbove(walkerUid, stepsUid), Is.True, "walked onto the steps, it is on them");
            Assert.That(Elevation(walkerUid)!.Height, Is.EqualTo(6f), "as high as they are");
        });

        await PushUntil(walkerUid, east, () => X(walkerUid) > 2.5f);
        await Server.WaitAssertion(() =>
            Assert.That(IsAbove(walkerUid, tableUid), Is.True, "walked on, up on the table"));

        await PushUntil(walkerUid, east, () => X(walkerUid) > 3.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Elevation(walkerUid)!.Height, Is.Zero, "stepped off the far side, down on the floor");
            Assert.That(Elevation(walkerUid)!.Leaving, Is.Empty, "clear of the table's edge");
        });
    }

    /// <summary>
    ///     Sloped steps facing a table: floor behind where the slope starts, then higher the further up it something is,
    ///         and from anywhere on it, onto the table.
    /// </summary>
    [Test]
    public async Task SlopedStepsRiseTowardsWhatTheyFace()
    {
        await CreateRow();
        var stepsUid = await SpawnAt(_slopedSteps, 1);
        var tableUid = await SpawnAt(_table, 2);
        var walkerUid = await SpawnAt(_walker, 0);
        await Server.WaitPost(() =>
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(stepsUid, Direction.East.ToAngle()));
        await RunTicksSync(5);

        var east = new Vector2(2f, 0f);

        await PushUntil(walkerUid, east, () => X(walkerUid) > 1.25f);
        await Server.WaitAssertion(() =>
            Assert.That(IsAbove(walkerUid, stepsUid), Is.False, "the back half, behind the slope, is floor"));

        var heightPartWay = 0f;
        await PushUntil(walkerUid, east, () => X(walkerUid) > 1.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAbove(walkerUid, stepsUid), Is.True, "on the slope");
            heightPartWay = Elevation(walkerUid)!.Height;
            Assert.That(heightPartWay, Is.InRange(0.01f, 5.99f), "part way up it");
        });

        await PushUntil(walkerUid, east, () => X(walkerUid) > 1.85f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Elevation(walkerUid)!.Height, Is.GreaterThan(heightPartWay), "higher further up");
            Assert.That(Elevation(walkerUid)!.Height, Is.LessThan(6f), "precondition: not yet up to the table");
        });

        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(walkerUid), Is.LessThan(ClientDepth(tableUid)),
                "up against the table and lower than it, drawn under it"));

        await PushUntil(walkerUid, east, () => X(walkerUid) > 2.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAbove(walkerUid, tableUid), Is.True, "and onto the table");
            Assert.That(Elevation(walkerUid)!.Behind, Is.Empty, "no longer lower than it");
        });

        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(walkerUid), Is.GreaterThan(ClientDepth(tableUid)), "on top of it, drawn over it"));
    }

    [Test]
    public async Task AgainstATableOnTheFloorIsDrawnUnderIt()
    {
        await CreateRow();
        var tableUid = await SpawnAt(_table, 1);
        var walkerUid = await SpawnAt(_walker, 0);
        await RunTicksSync(5);

        await Push(walkerUid, new Vector2(2f, 0f), 0.5f);
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(walkerUid), Is.LessThan(1f), "precondition: stopped against the table");
            Assert.That(Elevation(walkerUid)!.Behind, Does.Contain(tableUid), "lower than the table it is up against");
        });

        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(walkerUid), Is.LessThan(ClientDepth(tableUid)), "drawn under it"));
    }

    private int ClientDepth(EntityUid serverUid) => CComp<SpriteComponent>(ToClientUid(serverUid)).DrawDepth;

    /// <summary>
    ///     Drives <paramref name="uid"/> by physics at <paramref name="velocity"/> until <paramref name="reached"/>, failing
    ///         if it hasn't in <paramref name="maxSeconds"/>: something in the way. Tile friction slows it under the
    ///         velocity set, so how long that takes isn't guessed.
    /// </summary>
    private async Task PushUntil(EntityUid uid, Vector2 velocity, Func<bool> reached, float maxSeconds = 3f)
    {
        var physicsSystem = SEntMan.System<SharedPhysicsSystem>();
        var ticks = (int) (maxSeconds * SGameTiming.TickRate);
        var done = false;
        for (var i = 0; i < ticks && !done; i++)
        {
            await Server.WaitPost(() =>
            {
                physicsSystem.WakeBody(uid);
                physicsSystem.SetLinearVelocity(uid, velocity);
            });
            await RunTicksSync(1);
            await Server.WaitPost(() => done = reached());
        }

        await Server.WaitPost(() => physicsSystem.SetLinearVelocity(uid, Vector2.Zero));
        await RunTicksSync(1);
        Assert.That(done, Is.True, $"never got there: stopped at x {X(uid)}");
    }

    [Test]
    public async Task ItemThatMovedLastIsDrawnOverTheOthers()
    {
        await CreateRow();
        var firstUid = await SpawnAt(_item, 1);
        var secondUid = await SpawnAt(_item, 0);
        await RunTicksSync(5);

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(secondUid, Tile(1)));
        await RunTicksSync(5);

        await Client.WaitAssertion(() =>
            Assert.That(
                CComp<SpriteComponent>(ToClientUid(secondUid)).RenderOrder,
                Is.GreaterThan(CComp<SpriteComponent>(ToClientUid(firstUid)).RenderOrder),
                "put on the pile last, drawn over it"));
    }
}
