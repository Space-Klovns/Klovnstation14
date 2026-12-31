#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Disposal.Components;
using Content.Shared.Disposal.Unit;
using Content.Shared.Power.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Disposal;

/// <summary>
///     A disposal unit draws its working power only while it builds its pressure up again after a flush.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedDisposalUnitSystem))]
public sealed class KsDisposalUnitPowerTest : GameTest
{
    private static readonly EntProtoId DisposalUnit = "DisposalUnit";
    private static readonly EntProtoId DisposalTrunk = "DisposalTrunk";

    [Test]
    public async Task DrawsWorkingPowerOnlyWhileRepressurizing()
    {
        var map = await Pair.CreateTestMap();
        var disposalSystem = Server.System<SharedDisposalUnitSystem>();
        var unitUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(DisposalTrunk, map.GridCoords);
            unitUid = SSpawnAtPosition(DisposalUnit, map.GridCoords);
            Server.System<PowerReceiverSystem>().SetNeedsPower(unitUid, false);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            AssertLoad(unitUid, working: false, "before a flush");
            Assert.That(disposalSystem.TryFlush(unitUid, SEntMan.GetComponent<DisposalUnitComponent>(unitUid)), "precondition: it flushes");
        });

        Assert.That(await RunUntilState(DisposalsPressureState.Pressurizing), "precondition: it repressurizes");
        await Server.WaitAssertion(() => AssertLoad(unitUid, working: true, "while repressurizing"));

        Assert.That(await RunUntilState(DisposalsPressureState.Ready), "precondition: it is ready again");
        await Server.WaitAssertion(() => AssertLoad(unitUid, working: false, "once ready again"));
        return;

        async Task<bool> RunUntilState(DisposalsPressureState state)
        {
            const float maxSeconds = 120f;
            var ticks = (int)(maxSeconds * (float)Server.ResolveDependency<IGameTiming>().TickRate);
            for (var i = 0; i < ticks; i += 5)
            {
                await Pair.RunTicksSync(5);
                if (SEntMan.GetComponent<DisposalUnitComponent>(unitUid).State == state)
                    return true;
            }

            return false;
        }
    }

    private void AssertLoad(EntityUid unitUid, bool working, string when)
    {
        var powerStateComponent = SEntMan.GetComponent<PowerStateComponent>(unitUid);
        Assert.That(powerStateComponent.WorkingPowerDraw, Is.GreaterThan(powerStateComponent.IdlePowerDraw), "precondition: working takes more power");
        Assert.That(SEntMan.GetComponent<ApcPowerReceiverComponent>(unitUid).Load,
            Is.EqualTo(working ? powerStateComponent.WorkingPowerDraw : powerStateComponent.IdlePowerDraw), $"the unit's load {when}");
    }
}
