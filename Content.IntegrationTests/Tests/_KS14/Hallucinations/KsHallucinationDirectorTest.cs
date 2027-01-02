#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     When a victim is sent something, and what.
/// </summary>
[TestFixture]
[TestOf(typeof(KsHallucinationDirectorSystem))]
public sealed class KsHallucinationDirectorTest : KsHallucinationTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = true };

    private readonly ProtoId<KsHallucinationProfilePrototype> _mostlyUnsendable = "KsHallucinationTestMostlyUnsendable";

    // The weights all but guarantee the credited line is drawn first.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksHallucinationProfile
  id: KsHallucinationTestMostlyUnsendable
  stages:
  - after: 0
    minInterval: 1000
    maxInterval: 2000
    pool:
      KsHallucinationTestCredited: 1000000
      KsHallucinationTestSound: 0.000001
";

    [Test]
    public async Task EachStageHasItsOwnPoolAndInterval()
    {
        await SetUpMapsAsync();
        var player = await SpawnAsync(At(Zone), ServerSession);
        var stages = SProtoMan.Index(Profile).Stages;

        await Server.WaitAssertion(() =>
        {
            var victim = SEntMan.GetComponent<KsHallucinationVictimComponent>(player);
            Assert.That(victim.NextEvent - victim.EnteredAt, Is.GreaterThanOrEqualTo(stages[0].MinInterval), "the first event is an interval after entry");
        });
        Assert.That(Received, Is.Empty, "nothing happens on entry");

        foreach (var stage in stages)
        {
            Received.Clear();
            await MakeDueAsync(player, stage.After);

            Assert.That(Received.Select(message => message.Id), Is.EqualTo(new[] { stage.Pool.Keys.Single() }), $"the stage after {stage.After}");
            await Server.WaitAssertion(() =>
            {
                var wait = SEntMan.GetComponent<KsHallucinationVictimComponent>(player).NextEvent!.Value - Server.ResolveDependency<IGameTiming>().CurTime;
                // A few ticks have passed since the roll.
                Assert.That(wait, Is.InRange(stage.MinInterval - TimeSpan.FromSeconds(5), stage.MaxInterval), $"the stage after {stage.After}");
            });
        }
    }

    [Test]
    public async Task WhatCannotBeSentDoesNotUseUpTheTurn()
    {
        await SetUpMapsAsync();
        var player = await SpawnAsync(At(Zone), ServerSession);
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // A pool that draws the line nobody can be credited with first.
            SEntMan.GetComponent<KsHallucinationVictimComponent>(player).Profile = _mostlyUnsendable;
#pragma warning restore RA0002
        });

        await MakeDueAsync(player, TimeSpan.Zero);

        Assert.That(Received.Select(message => message.Id), Is.EqualTo(new[] { Sound }), "alone, so the rest of the pool is drawn from");
    }

    [Test]
    public async Task ADetachedBodyKeepsItsStateAndResumes()
    {
        await SetUpMapsAsync();
        var body = await SpawnAsync(At(Zone), ServerSession);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, null));
        await Pair.RunTicksSync(3);
        await AssertVictimAsync(body, true, "a body whose player left it in the zone");

        TimeSpan? due = null;
        TimeSpan entered = default;
        await MakeDueAsync(body, TimeSpan.Zero);
        await Server.WaitAssertion(() =>
        {
            var victim = SEntMan.GetComponent<KsHallucinationVictimComponent>(body);
            due = victim.NextEvent;
            entered = victim.EnteredAt;
            Assert.That(due, Is.LessThanOrEqualTo(Server.ResolveDependency<IGameTiming>().CurTime), "no event is rolled for a body with no player");
        });

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, body));
        await Pair.RunTicksSync(5);

        Assert.That(Received.Select(message => message.Id), Is.EqualTo(new[] { Sound }), "the event that was due arrives");
        await Server.WaitAssertion(() =>
        {
            var victim = SEntMan.GetComponent<KsHallucinationVictimComponent>(body);
            Assert.That(victim.EnteredAt, Is.EqualTo(entered), "reattaching does not start over");
            Assert.That(victim.NextEvent, Is.GreaterThan(due!.Value));
        });
    }

    [Test]
    public async Task ADetachedBodyMovedOutLosesItsState()
    {
        await SetUpMapsAsync();
        var body = await SpawnAsync(At(Zone), ServerSession);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, null));
        await Pair.RunTicksSync(3);

        await MoveAsync(body, At(Outside));
        await AssertVictimAsync(body, false, "moved out of the zone with no player");
    }

    /// <summary>
    ///     Only the session asked for gets a message: the one real client stands beside a dummy player.
    /// </summary>
    [Test]
    public async Task OnlyTheTargetIsSentTheEvent()
    {
        await SetUpMapsAsync();
        var other = await Server.AddDummySession();
        await SpawnAsync(At(Zone), ServerSession);
        await SpawnAsync(At(Zone, 0.2f), other);

        await SendAsync(other, expected: true);
        Assert.That(Received, Is.Empty, "a message for someone else reached this client");

        await SendAsync(ServerSession!, expected: true);
        Assert.That(Received.Select(message => message.Id), Is.EqualTo(new[] { Sound }), "control: one meant for this client does");
    }

    private async Task SendAsync(Robust.Shared.Player.ICommonSession session, bool expected)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsPrivateHallucinationSystem>().TrySend(session, Sound), Is.EqualTo(expected)));
        await Pair.RunTicksSync(5);
    }

    /// <summary>
    ///     Backdates a victim's arrival, and makes its next event due now.
    /// </summary>
    private async Task MakeDueAsync(EntityUid uid, TimeSpan timeInZone)
    {
        await Server.WaitPost(() =>
        {
            var curTime = Server.ResolveDependency<IGameTiming>().CurTime;
            var victim = SEntMan.GetComponent<KsHallucinationVictimComponent>(uid);
#pragma warning disable RA0002 // Saves waiting out the stage.
            victim.EnteredAt = curTime - timeInZone;
            victim.NextEvent = curTime;
#pragma warning restore RA0002
        });
        await Pair.RunTicksSync(5);
    }
}
