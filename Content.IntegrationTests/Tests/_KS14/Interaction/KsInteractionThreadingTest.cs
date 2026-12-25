using System;
using System.Collections.Concurrent;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Interaction;

/// <summary>
///     The engine checks the range of every open window on several threads at once, so a range check may keep nothing in
///         the system while it runs.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedInteractionSystem))]
public sealed class KsInteractionThreadingTest : GameTest
{
    private const int Checks = 20000;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsInteractionThreadingTestWall
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        layer:
        - Impassable
";

    [Test]
    public async Task ChecksAtOnceKeepTheirOwnAnswers()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();
        var interactionSystem = server.System<SharedInteractionSystem>();
        var origin = new MapCoordinates(new Vector2(50f, 50f), map.MapId);
        var blocked = origin.Offset(new Vector2(1.5f, 0f));
        var clear = origin.Offset(new Vector2(-1.5f, 0f));

        await server.WaitPost(() => server.EntMan.SpawnEntity("KsInteractionThreadingTestWall", origin.Offset(new Vector2(0.75f, 0f))));
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(interactionSystem.InRangeUnobstructed(origin, blocked), Is.False, "The wall is not in the way, so this proves nothing.");
            Assert.That(interactionSystem.InRangeUnobstructed(origin, clear), Is.True, "Nothing should be in the way on this side.");

            var wrong = new ConcurrentQueue<string>();
            Parallel.For(0, Checks, index =>
            {
                var expectClear = index % 2 == 0;

                try
                {
                    if (interactionSystem.InRangeUnobstructed(origin, expectClear ? clear : blocked) != expectClear)
                        wrong.Enqueue(expectClear ? "blocked with nothing in the way" : "clear through the wall");
                }
                catch (Exception exception)
                {
                    wrong.Enqueue(exception.GetType().Name);
                }
            });

            Assert.That(wrong, Is.Empty, $"{wrong.Count} of {Checks} checks went wrong.");
        });
    }
}
