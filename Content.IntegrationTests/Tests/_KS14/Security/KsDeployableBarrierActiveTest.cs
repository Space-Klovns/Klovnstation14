#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Lock;
using Content.Shared.Security.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Security;

/// <summary>The active deployable barrier is a barrier that is already locked: anchored and solid from the start.</summary>
public sealed class KsDeployableBarrierActiveTest : GameTest
{
    private static readonly EntProtoId ActiveBarrier = "KsDeployableBarrierActive";

    [Test]
    public async Task SpawnsDeployedAndUnlocksIntoAnOrdinaryBarrier()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var barrier = SEntMan.SpawnAtPosition(ActiveBarrier, testMap.GridCoords);
            var barrierComponent = SEntMan.GetComponent<DeployableBarrierComponent>(barrier);
            var lockSystem = SEntMan.System<LockSystem>();
            var transform = SEntMan.GetComponent<TransformComponent>(barrier);

            bool IsSolid() => SEntMan.GetComponent<FixturesComponent>(barrier).Fixtures[barrierComponent.FixtureId].Hard;

            Assert.That(lockSystem.IsLocked(barrier), "Spawns locked.");
            Assert.That(transform.Anchored, "Spawns anchored.");
            Assert.That(IsSolid(), "Its barrier fixture blocks movement.");

            lockSystem.Unlock(barrier, null);
            Assert.That(transform.Anchored, Is.False, "Unlocking releases it.");
            Assert.That(IsSolid(), Is.False, "Unlocked, it no longer blocks.");
        });
    }
}
