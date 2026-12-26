#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The yes or no obstruction checks: what is ignored does not end the ray, and what an item or other target is
///         stuck in is left out for it alone.
/// </summary>
public sealed class KsNpcObstructionTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const float Range = 10f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsObstructionWall
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        hard: true
        layer:
        - Impassable

- type: entity
  id: KsObstructionPlain
  components:
  - type: Physics
    bodyType: Static

- type: entity
  id: KsObstructionItem
  parent: KsObstructionPlain
  components:
  - type: Item
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.1
        hard: false
";

    [Test]
    public async Task TestIgnoredAndStuck()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var interactionSystem = entManager.System<SharedInteractionSystem>();

            MapCoordinates At(float x, float y)
            {
                return new MapCoordinates(new Vector2(x, y), map.MapId);
            }

            var nearUid = entManager.SpawnEntity("KsObstructionWall", At(12f, 0f));

            bool Clear(EntityUid ignoredUid)
            {
                return interactionSystem.InRangeUnobstructed(At(10f, 0f), At(16f, 0f), Range, predicate: uid => uid == ignoredUid);
            }

            Assert.That(Clear(EntityUid.Invalid), Is.False, "a wall in the way");
            Assert.That(Clear(nearUid), Is.True, "only an ignored wall in the way");

            entManager.SpawnEntity("KsObstructionWall", At(14f, 0f));
            Assert.That(Clear(nearUid), Is.False, "a wall behind an ignored one");

            var originUid = entManager.SpawnEntity("KsObstructionPlain", At(0f, 10f));
            entManager.SpawnEntity("KsObstructionWall", At(3f, 10f));
            var plainUid = entManager.SpawnEntity("KsObstructionPlain", At(3f, 10f));
            var itemUid = entManager.SpawnEntity("KsObstructionItem", At(3f, 10f));
            var openUid = entManager.SpawnEntity("KsObstructionPlain", At(0f, 13f));

            Assert.That(interactionSystem.InRangeUnobstructed(originUid, openUid, Range), Is.True, "nothing in the way");
            Assert.That(interactionSystem.InRangeUnobstructed(originUid, plainUid, Range), Is.False, "inside a wall");
            Assert.That(interactionSystem.InRangeUnobstructed(originUid, itemUid, Range), Is.True, "an item stuck in a wall");
        });
    }
}
