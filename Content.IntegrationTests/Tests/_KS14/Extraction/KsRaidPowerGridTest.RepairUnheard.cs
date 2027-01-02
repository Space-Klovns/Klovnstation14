#nullable enable
using Content.Server.Power.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Repair work that comes or goes with nothing raised for it: the regular look over the raid map finds it.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [Test]
    public async Task AnApcBoltedBackWithItsBreakerOpenIsClosed()
    {
        var (_, _, strip, raidMapUid) = await SetUpCrewAtSector(1);
        var transformSystem = Server.System<SharedTransformSystem>();

        await Server.WaitPost(() =>
        {
            transformSystem.Unanchor(strip.Apc);
            Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Pair.RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, "precondition: the district is dark");
            Assert.That(transformSystem.AnchorEntity((strip.Apc, SComp<TransformComponent>(strip.Apc))), Is.True);
        });

        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, "its breaker is the crew's to close once it is bolted down"));
    }

    [Test]
    public async Task AJobEndsWhenTheApcIsDestroyedUnderIt()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);
        await Server.WaitPost(() => Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false));
        await WaitUntil(() => HasJob(near, strip));
        // So that nothing the district going dark asked of the dispatcher is still to come.
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
        {
            Assert.That(HasJob(near, strip), Is.True, "precondition: one is sent for the breaker");
            SEntMan.DeleteEntity(strip.Apc);
        });

        await WaitUntilRepaired(() => !OnAJob(near));
        await Server.WaitAssertion(() =>
        {
            Assert.That(OnAJob(near), Is.False, "there is nothing left to do, and it goes back to its post");
            Assert.That(OnAJob(far), Is.False);
        });
    }
}
