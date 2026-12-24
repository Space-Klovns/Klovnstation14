using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Emissive;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Emissive;
using Robust.Shared.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Emissive;

/// <summary>
///     The sprites gathered to cover an emitter's bloom are those the engine draws over it, in the engine's order.
/// </summary>
[TestFixture]
[TestOf(typeof(KsEmissiveOcclusionSystem))]
public sealed class KsEmissiveOcclusionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestEmitBase
  abstract: true
  components:
  - type: Sprite
    sprite: Objects/Materials/Sheets/metal.rsi
    layers:
    - state: steel
      map: [ base ]

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitMachine
  components:
  - type: Sprite
    drawdepth: Objects
  - type: EmissiveLayers
    layers: [ base ]

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitWallmount
  components:
  - type: Sprite
    drawdepth: WallMountedItems
  - type: EmissiveLayers
    layers: [ base ]

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitItemEmitter
  components:
  - type: Sprite
    drawdepth: Items
  - type: EmissiveLayers
    layers: [ base ]

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitOffsetEmitter
  components:
  - type: Sprite
    drawdepth: Objects
  - type: EmissiveLayers
    glowRadius: 0.1
    lightOffset: 0,-1.5
    layers: [ base ]

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitItem
  components:
  - type: Sprite
    drawdepth: Items

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitStealthItem
  components:
  - type: Sprite
    drawdepth: Items
  - type: Stealth

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitFloorThing
  components:
  - type: Sprite
    drawdepth: FloorObjects

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitWall
  components:
  - type: Sprite
    drawdepth: Walls

- type: entity
  parent: KsTestEmitBase
  id: KsTestEmitMob
  components:
  - type: Sprite
    drawdepth: Mobs
";

    private readonly EntProtoId _machine = "KsTestEmitMachine";
    private readonly EntProtoId _wallmount = "KsTestEmitWallmount";
    private readonly EntProtoId _itemEmitter = "KsTestEmitItemEmitter";
    private readonly EntProtoId _offsetEmitter = "KsTestEmitOffsetEmitter";
    private readonly EntProtoId _item = "KsTestEmitItem";
    private readonly EntProtoId _stealthItem = "KsTestEmitStealthItem";
    private readonly EntProtoId _floorThing = "KsTestEmitFloorThing";
    private readonly EntProtoId _wall = "KsTestEmitWall";
    private readonly EntProtoId _mob = "KsTestEmitMob";

    private async Task<TestMapDataHolder> Setup()
    {
        return new TestMapDataHolder(await Pair.CreateTestMap());
    }

    private sealed record TestMapDataHolder(Robust.UnitTesting.Pool.TestMapData Map);

    private async Task<EntityUid> SpawnAt(TestMapDataHolder holder, EntProtoId prototype, float x, float y)
    {
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = SSpawnAtPosition(prototype, holder.Map.GridCoords.Offset(new Vector2(x, y)));

            // Off the one tile, a spawn is parented to the map, whose sprites aren't in the grid's tree.
            SEntMan.System<Robust.Shared.GameObjects.SharedTransformSystem>()
                .SetCoordinates(uid, new EntityCoordinates(holder.Map.Grid.Owner, new Vector2(x, y)));
        });
        return uid;
    }

    /// <summary>
    ///     What would be drawn into the emission map for the emitters at the grid's tree, on the client, in order.
    /// </summary>
    private List<KsEmissionSprite> Gather(TestMapDataHolder holder, Angle eyeRotation = default)
    {
        var grid = new Entity<MapGridComponent>(holder.Map.CGridUid, CEntMan.GetComponent<MapGridComponent>(holder.Map.CGridUid));
        var treeComponent = CEntMan.GetComponent<EmissiveTreeComponent>(holder.Map.CGridUid);
        var emitters = new List<ComponentTreeEntry<EmissiveLayersComponent>>();
        treeComponent.Tree.QueryAabb(ref emitters,
            static (ref List<ComponentTreeEntry<EmissiveLayersComponent>> list, in ComponentTreeEntry<EmissiveLayersComponent> entry) =>
            {
                list.Add(entry);
                return true;
            },
            new Box2(-100, -100, 100, 100),
            approx: true);

        var result = new List<KsEmissionSprite>();
        CEntMan.System<KsEmissiveOcclusionSystem>().GatherEmissionSprites(result,
            grid,
            emitters.ConvertAll(entry => new KsInViewEmitter(entry, Box2.CenteredAround(entry.Transform.LocalPosition, Vector2.One))),
            eyeRotation);
        return result;
    }

    private static int IndexOf(List<KsEmissionSprite> sprites, EntityUid uid)
    {
        return sprites.FindIndex(sprite => sprite.Uid == uid);
    }

    [Test]
    public async Task ItemOnEmitterIsGatheredAfterIt()
    {
        var holder = await Setup();
        var machine = await SpawnAt(holder, _machine, 0.5f, 0.5f);
        var item = await SpawnAt(holder, _item, 0.5f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var gathered = Gather(holder);
            var machineIndex = IndexOf(gathered, ToClientUid(machine));
            var itemIndex = IndexOf(gathered, ToClientUid(item));
            Assert.That(machineIndex, Is.GreaterThanOrEqualTo(0), "the emitter is gathered");
            Assert.That(itemIndex, Is.GreaterThan(machineIndex), "the item on it is gathered, drawn after it");
        });
    }

    [Test]
    public async Task SpritesBelowTheEmitterAreNotGathered()
    {
        var holder = await Setup();
        await SpawnAt(holder, _machine, 0.5f, 0.5f);
        var floorThing = await SpawnAt(holder, _floorThing, 0.5f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
            Assert.That(IndexOf(Gather(holder), ToClientUid(floorThing)), Is.EqualTo(-1), "a floor sprite is drawn under the emitter"));
    }

    [Test]
    public async Task DistantItemIsNotGathered()
    {
        var holder = await Setup();
        await SpawnAt(holder, _machine, 0.5f, 0.5f);
        var item = await SpawnAt(holder, _item, 3.5f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var found = new List<ComponentTreeEntry<SpriteComponent>>();
            Assert.That(CEntMan.GetComponent<Robust.Client.ComponentTrees.SpriteTreeComponent>(holder.Map.CGridUid).Tree
                .QueryAabb(new Box2(-100, -100, 100, 100), approx: true).Any(entry => entry.Uid == ToClientUid(item)),
                Is.True, "precondition: the item is in the grid's sprite tree");
            Assert.That(IndexOf(Gather(holder), ToClientUid(item)), Is.EqualTo(-1), "an item three tiles away covers nothing");
        });
    }

    [Test]
    public async Task WallmountIsNotCoveredByItsWallButByAMobInFront()
    {
        var holder = await Setup();
        await SpawnAt(holder, _wall, 0.5f, 0.5f);
        var wallmount = await SpawnAt(holder, _wallmount, 0.5f, 0.5f);
        var mob = await SpawnAt(holder, _mob, 0.5f, 0.0f);
        var farMob = await SpawnAt(holder, _mob, 0.5f, -3.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var gathered = Gather(holder);
            var wallmountIndex = IndexOf(gathered, ToClientUid(wallmount));
            Assert.That(wallmountIndex, Is.GreaterThanOrEqualTo(0), "the wallmount is gathered");
            Assert.That(gathered.Any(sprite => sprite.DrawDepth == (int)Content.Shared.DrawDepth.DrawDepth.Walls), Is.False,
                "its wall is drawn before it and covers nothing");
            Assert.That(IndexOf(gathered, ToClientUid(mob)), Is.GreaterThan(wallmountIndex), "a mob overlapping it is drawn after it");
            Assert.That(IndexOf(gathered, ToClientUid(farMob)), Is.EqualTo(-1), "a mob that doesn't overlap covers nothing");
        });
    }

    [Test]
    public async Task StealthedItemIsNotGatheredUntilStealthEnds()
    {
        var holder = await Setup();
        await SpawnAt(holder, _machine, 0.5f, 0.5f);
        var item = await SpawnAt(holder, _stealthItem, 0.5f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
            Assert.That(IndexOf(Gather(holder), ToClientUid(item)), Is.EqualTo(-1), "a stealthed sprite would show its silhouette"));

        await Server.WaitPost(() => SEntMan.System<Content.Server.Stealth.StealthSystem>().SetEnabled(item, false));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
            Assert.That(IndexOf(Gather(holder), ToClientUid(item)), Is.GreaterThanOrEqualTo(0), "gathered once stealth ends"));
    }

    [Test]
    public async Task EmitterItemOnEmitterMachineIsGatheredAfterItAsAnEmitter()
    {
        var holder = await Setup();
        var machine = await SpawnAt(holder, _machine, 0.5f, 0.5f);
        var emitterItem = await SpawnAt(holder, _itemEmitter, 0.5f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var gathered = Gather(holder);
            var machineIndex = IndexOf(gathered, ToClientUid(machine));
            var itemIndex = IndexOf(gathered, ToClientUid(emitterItem));
            Assert.That(machineIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(itemIndex, Is.GreaterThan(machineIndex), "the item is drawn after the machine");
            Assert.That(gathered[itemIndex].IsEmitter, Is.True, "and its emissive layers stay coloured");
            Assert.That(gathered.Count(sprite => sprite.Uid == ToClientUid(emitterItem)), Is.EqualTo(1), "once, though it is both");
        });
    }

    [Test]
    public async Task LowerOnScreenSortsLaterAndTiesFallToUid()
    {
        var holder = await Setup();
        await SpawnAt(holder, _machine, 0.5f, 0.5f);
        var high = await SpawnAt(holder, _item, 0.5f, 0.8f);
        var low = await SpawnAt(holder, _item, 0.5f, 0.2f);
        var tieFirst = await SpawnAt(holder, _item, 0.6f, 0.5f);
        var tieSecond = await SpawnAt(holder, _item, 0.6f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var gathered = Gather(holder);
            Assert.That(IndexOf(gathered, ToClientUid(low)), Is.GreaterThan(IndexOf(gathered, ToClientUid(high))),
                "the lower item draws later");
            Assert.That(IndexOf(gathered, ToClientUid(tieSecond)), Is.GreaterThan(IndexOf(gathered, ToClientUid(tieFirst))),
                "equal keys order by uid");

            // Turning the eye over turns the screen over.
            var turned = Gather(holder, Angle.FromDegrees(180));
            Assert.That(IndexOf(turned, ToClientUid(low)), Is.LessThan(IndexOf(turned, ToClientUid(high))),
                "from the other side, the other item is lower");
        });
    }

    [Test]
    public async Task EmitterTreeReachesItsOffsetLight()
    {
        var holder = await Setup();
        var emitter = await SpawnAt(holder, _offsetEmitter, 0.5f, 0.5f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var found = new List<ComponentTreeEntry<EmissiveLayersComponent>>();
            var treeComponent = CEntMan.GetComponent<EmissiveTreeComponent>(holder.Map.CGridUid);

            // Covers only where the light is, a metre and a half below the sprite.
            treeComponent.Tree.QueryAabb(ref found,
                static (ref List<ComponentTreeEntry<EmissiveLayersComponent>> list, in ComponentTreeEntry<EmissiveLayersComponent> entry) =>
                {
                    list.Add(entry);
                    return true;
                },
                Box2.CenteredAround(new Vector2(0.5f, -1.0f), new Vector2(0.2f, 0.2f)),
                approx: true);

            Assert.That(found.Any(entry => entry.Uid == ToClientUid(emitter)), Is.True, "the tree reaches the offset light");
        });
    }
}
