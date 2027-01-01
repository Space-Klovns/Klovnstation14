#nullable enable
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     An item fired from a gun points where it was shot, and keeps to it; one thrown by hand tumbles as ever.
/// </summary>
[TestOf(typeof(ThrowingSystem))]
public sealed class KsShotItemRotationTest : InteractionTest
{
    private const string Item = "KsShotItemRotationTestItem";
    private const string OffsetItem = "KsShotItemRotationTestOffsetItem";
    private const float OffsetDegrees = 90f;

    private static readonly EntProtoId Syringe = "Syringe";
    private static readonly Vector2 Direction = new(3f, 4f);

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: BaseItem
  id: {Item}

- type: entity
  parent: BaseItem
  id: {OffsetItem}
  components:
  - type: ThrowingAngle
    angularVelocity: true
    angle: 90

- type: entity
  parent: BaseItem
  id: {Item}Gun
  components:
  - type: Gun
    minAngle: 0
    maxAngle: 0
    projectileSpeed: 5
  - type: BasicEntityAmmoProvider
    proto: {Item}
    capacity: 1
    count: 1

- type: entity
  parent: {Item}Gun
  id: {OffsetItem}Gun
  components:
  - type: BasicEntityAmmoProvider
    proto: {OffsetItem}
    capacity: 1
    count: 1
";

    [Test]
    [TestCase(Item, 0f, 0f)]
    [TestCase(OffsetItem, OffsetDegrees, 0f)] // as a sprite drawn pointing elsewhere says it is
    [TestCase(Item, 0f, 37f)]
    [TestCase(OffsetItem, OffsetDegrees, 37f)]
    public async Task ShotItemPointsWhereItIsShot(string item, float offsetDegrees, float gridDegrees)
    {
        await Server.WaitPost(() => Transform.SetWorldRotation(MapData.Grid, Angle.FromDegrees(gridDegrees)));
        await RunTicks(5);

        var itemUid = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var origin = Transform.GetMapCoordinates(SPlayer);
            Assert.That(SEntMan.GetComponent<TransformComponent>(SPlayer).GridUid, Is.EqualTo(MapData.Grid.Owner), "precondition: the shooter stands on the grid");

            var gunUid = SEntMan.SpawnEntity($"{item}Gun", origin);
            var target = Transform.ToCoordinates(MapData.MapUid, origin.Offset(Direction));
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(SPlayer, (gunUid, SEntMan.GetComponent<GunComponent>(gunUid)), target), "the gun failed to fire");

            var enumerator = SEntMan.EntityQueryEnumerator<ThrownItemComponent, MetaDataComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var metaDataComponent))
            {
                if (metaDataComponent.EntityPrototype?.ID == item)
                    itemUid = uid;
            }

            Assert.That(itemUid.Valid, "precondition: the item was thrown");
        });

        var expected = Direction.ToWorldAngle() + Angle.FromDegrees(offsetDegrees);
        for (var tick = 0; tick < 10; tick++)
        {
            await RunTicks(1);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(itemUid).LinearVelocity.Length(), Is.GreaterThan(1f), "precondition: the item is flying");

                var rotation = Transform.GetWorldRotation(itemUid);
                Assert.That(Math.Abs(Angle.ShortestDistance(rotation, expected).Degrees), Is.LessThan(1.0),
                    $"on tick {tick} the item is turned to {rotation.Degrees}, not {expected.Degrees}");
            });
        }
    }

    [Test]
    public async Task ItemThrownByHandStillSpins([Values(Item, OffsetItem)] string item)
    {
        await Server.WaitAssertion(() =>
        {
            var itemUid = SEntMan.SpawnEntity(item, Transform.GetMapCoordinates(SPlayer));
            SEntMan.System<ThrowingSystem>().TryThrow(itemUid, Direction, baseThrowSpeed: 5f, user: SPlayer);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(itemUid).AngularVelocity, Is.Not.Zero, "the item does not spin");
        });
    }

    /// <summary>
    ///     A syringe is drawn with its needle to the bottom left: whether a gun fires it as a projectile or just throws it, it
    ///         turns to point that forward. Thrown by hand, it spins.
    /// </summary>
    [Test]
    public async Task SyringeFliesNeedleFirst()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(ProtoMan.Index(Syringe).TryGetComponent<ThrowingAngleComponent>(out var throwingAngleComponent, Factory));
            Assert.That(ProtoMan.Index(Syringe).TryGetComponent<ProjectileComponent>(out var projectileComponent, Factory));
            Assert.That(ProtoMan.Index(Syringe).Components, Does.ContainKey("Injector"), "the partial replaced upstream's syringe");

            var needle = new Vector2(-1f, -1f).ToWorldAngle(); // as it is drawn, unturned
            Assert.Multiple(() =>
            {
                Assert.That(throwingAngleComponent!.AngularVelocity, "a syringe thrown by hand no longer spins");
                Assert.That(Math.Abs(Angle.ShortestDistance(throwingAngleComponent.Angle + needle, Angle.Zero).Degrees), Is.LessThan(1.0), "thrown out of a gun, it does not point forward");
                Assert.That(Math.Abs(Angle.ShortestDistance(projectileComponent!.Angle + needle, Angle.Zero).Degrees), Is.LessThan(1.0), "fired, it does not point forward");
            });
        });
    }
}
