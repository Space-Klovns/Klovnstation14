#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.MovementIllusion;
using Content.Shared.Alert;
using Robust.Shared.Containers;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.MovementIllusion;

/// <summary>
///     The hub ship's moving effect banishes what is loose on its map, and nothing inside a body or a container: a
///         body spawned on the illusion map keeps every part past the banish time, on the map and off it, and a loose
///         item parented straight to the map is still removed.
/// </summary>
[TestFixture]
[TestOf(typeof(MovementIllusionSystem))]
public sealed class KsMovementIllusionContainedTest : GameTest
{
    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private readonly EntProtoId _looseItem = "KsTestIllusionLooseItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestIllusionLooseItem
  components:
  - type: Transform
  - type: Physics
    bodyType: Dynamic
";

    private async Task RunPastBanishTime()
    {
        var ticks = (int) Math.Ceiling((MovementIllusionSystem.CleanupDelay + MovementIllusionSystem.UpdateInterval * 2).TotalSeconds
            * (float) Server.ResolveDependency<IGameTiming>().TickRate);
        await Server.WaitRunTicks(ticks);
    }

    [Test]
    public async Task BodyPartsSurviveOnTheIllusionMapAndAfterLeavingIt([Values] bool leaveMap)
    {
        var illusionMap = await Pair.CreateTestMap();
        var otherMap = await Pair.CreateTestMap();

        EntityUid body = default;
        EntityUid loose = default;
        List<EntityUid> parts = new();

        await Server.WaitPost(() =>
        {
            SEntMan.AddComponent<MovementIllusionMapComponent>(illusionMap.MapUid);
            SEntMan.AddComponent<MovementIllusionFocusComponent>(illusionMap.Grid.Owner);

            body = SEntMan.SpawnAtPosition(HumanPrototype, new EntityCoordinates(illusionMap.Grid, 0.5f, 0.5f));

            // The map has no air, so the body's alerts change minutes in. An alert changing on a body nobody is
            // controlling, with nothing else changing that tick, makes PVS log an error for sending an empty state.
            SEntMan.RemoveComponent<AlertsComponent>(body);

            // Thrown off the focus grid, so it is parented straight to the map.
            loose = SEntMan.SpawnAtPosition(_looseItem, new EntityCoordinates(illusionMap.Grid, 0.5f, 0.5f));
            SEntMan.System<SharedTransformSystem>().SetCoordinates(loose, new EntityCoordinates(illusionMap.MapUid, 50, 50));
        });

        await Server.WaitAssertion(() =>
        {
            parts = SEntMan.System<SharedContainerSystem>().GetAllContainers(body)
                .SelectMany(container => container.ContainedEntities).ToList();
            Assert.That(parts, Is.Not.Empty, "the body has parts to lose");
            Assert.That(SEntMan.HasComponent<MovementIllusionBanishedComponent>(loose),
                "the control item parented to the map is marked");
        });

        if (leaveMap)
        {
            await Server.WaitPost(() =>
                SEntMan.System<SharedTransformSystem>().SetCoordinates(body, new EntityCoordinates(otherMap.Grid, 0.5f, 0.5f)));
        }

        await RunPastBanishTime();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(body), Is.False, "the body is still there");

            foreach (var part in parts)
            {
                Assert.That(SEntMan.Deleted(part) || SEntMan.IsQueuedForDeletion(part), Is.False,
                    $"a body part was deleted by the illusion (left the map: {leaveMap})");
                Assert.That(SEntMan.HasComponent<MovementIllusionBanishedComponent>(part), Is.False,
                    "a body part carries a banish mark");
            }

            Assert.That(SEntMan.Deleted(loose) || SEntMan.IsQueuedForDeletion(loose),
                "the loose item on the illusion map is still removed");
        });
    }
}
