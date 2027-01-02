#nullable enable
using System;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.SpawnReturn;
using Content.Server.Shuttles.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Shuttles.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     Returning by the on-demand arrivals shuttle.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSpawnReturnSystem))]
public sealed class KsSpawnReturnArrivalsTest : KsSpawnReturnTestBase
{
    private async Task<EntityUid> ReturnNewBody(KsSpawnReturnDestination expected)
    {
        EntityUid bodyUid = default;
        await Server.WaitAssertion(() =>
        {
            bodyUid = SpawnAwayBody();
            Assert.That(Return(bodyUid), Is.EqualTo(expected));
        });
        return bodyUid;
    }

    [Test]
    public async Task AnIdleShuttleTakesThemAndLeaves()
    {
        await SetUpRound();

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsShuttleOnHoldingMap(), "precondition: it is idle");
            var bodyUid = SpawnAwayBody();

            Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
            Assert.That(GridOf(bodyUid), Is.EqualTo(ShuttleUid));
            Assert.That(SEntMan.GetComponent<BuckleComponent>(bodyUid).Buckled, "in a seat");
            // In the same tick: later on the shuttle would leave for anyone waiting aboard, whatever sent them there.
            Assert.That(SEntMan.HasComponent<FTLComponent>(ShuttleUid), "the shuttle is already off");
        });
    }

    [Test]
    public async Task OneLeftAboardEndsUpOnTheStation()
    {
        await SetUpRound();
        var bodyUid = await ReturnNewBody(KsSpawnReturnDestination.Arrivals);

        await RunUntil(IsShuttleAtStation, "the shuttle to arrive");
        await RunUntil(() => !IsShuttleAtStation() && !IsShuttleOnHoldingMap(), "the shuttle to leave");
        await RunUntil(IsShuttleOnHoldingMap, "the shuttle to return");

        await Server.WaitAssertion(() =>
        {
            Assert.That(GridOf(bodyUid), Is.EqualTo(StationGridUid), "on the station, not in space");
            Assert.That(SEntMan.HasComponent<PendingClockInComponent>(bodyUid), Is.False);
        });
    }

    [Test]
    public async Task BoardingADockedShuttleKeepsItDocked()
    {
        await SetUpRound();
        await ReturnNewBody(KsSpawnReturnDestination.Arrivals);
        await RunUntil(IsShuttleAtStation, "the shuttle to arrive");

        TimeSpan before = default;
        await Server.WaitPost(() => before = SEntMan.GetComponent<ArrivalsShuttleComponent>(ShuttleUid).NextTransfer);

        var bodyUid = await ReturnNewBody(KsSpawnReturnDestination.Arrivals);

        await Server.WaitAssertion(() =>
        {
            Assert.That(GridOf(bodyUid), Is.EqualTo(ShuttleUid));
            Assert.That(SEntMan.GetComponent<ArrivalsShuttleComponent>(ShuttleUid).NextTransfer, Is.GreaterThan(before),
                "the wait was pushed back");
        });
    }

    [Test]
    public async Task NobodyIsPutAboardALeavingShuttle()
    {
        await SetUpRound();
        await ReturnNewBody(KsSpawnReturnDestination.Arrivals);
        await RunUntil(IsShuttleAtStation, "the shuttle to arrive");
        await RunUntil(() => !IsShuttleAtStation(), "the shuttle to set off home");

        var bodyUid = await ReturnNewBody(KsSpawnReturnDestination.LateJoinPoint);

        await Server.WaitAssertion(() => Assert.That(GridOf(bodyUid), Is.EqualTo(StationGridUid)));
    }
}
