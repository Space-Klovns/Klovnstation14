#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     A strong blast still throws a loose item, but no faster than a hard throw by hand, rather than at its full throw
///         force.
/// </summary>
[TestFixture]
[TestOf(typeof(ExplosionSystem))]
public sealed class KsExplosionThrowsItemsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // Matches ExplosionSystem's cap: about a hard throw by hand.
    private const float MaxItemThrowSpeed = 10f;

    private readonly EntProtoId _item = "KsTestBlastThrownItem";
    private readonly ProtoId<ExplosionPrototype> _explosion = "KsTestItemThrowExplosion";

    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestItemThrowExplosion
  damagePerIntensity:
    types:
      Blunt: 0.01
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3

- type: entity
  parent: BaseItem
  id: KsTestBlastThrownItem
";

    [Test]
    public async Task StrongBlastThrowsItemsNoFasterThanByHand()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid itemUid = default;

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            for (var x = -8; x <= 8; x++)
            {
                for (var y = -8; y <= 8; y++)
                    mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), testMap.Tile.Tile);
            }

            itemUid = server.EntMan.SpawnAtPosition(_item, new EntityCoordinates(testMap.Grid, 1.5f, 0.5f));

            // Throw force on the item's tile is 10 * sqrt(intensity): well past the cap at this strength.
            var epicenter = server.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            server.System<ExplosionSystem>().QueueExplosion(epicenter, _explosion,
                totalIntensity: 400f, slope: 2f, maxTileIntensity: 60f, cause: null, canCreateVacuum: false);
        });

        var fastest = 0f;
        for (var i = 0; i < 30; i++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                var speed = server.EntMan.GetComponent<PhysicsComponent>(itemUid).LinearVelocity.Length();
                fastest = MathF.Max(fastest, speed);
            });
        }

        Assert.That(fastest, Is.GreaterThan(0f), "the blast did not throw the item");
        Assert.That(fastest, Is.LessThanOrEqualTo(MaxItemThrowSpeed + 0.01f), "the blast threw the item faster than a hard throw by hand");
    }
}
