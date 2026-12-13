#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A pad wears its shimmer for as long as someone holds on to it: gone when the hold is cancelled, and when it
///         completes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidChargeShimmerSystem))]
public sealed class KsRaidChargeShimmerTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestChargeShimmer
- type: ksRaidTravelEffects
  id: KsTestChargeEffects
  charge:
  - KsTestChargeShimmer
";

    private readonly EntProtoId _shimmer = "KsTestChargeShimmer";
    private readonly ProtoId<KsRaidTravelEffectsPrototype> _effects = "KsTestChargeEffects";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [Test]
    public async Task ShimmerLastsForTheHold()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid padUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            padUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.PadId, testMap.GridCoords);
            mobUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.MobId, testMap.GridCoords);
            SEntMan.EnsureComponent<KsRaidChargeShimmerComponent>(padUid).Effects = _effects;
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, KsRaidTestPrototypes.Ids.LongRuleId);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, 120f);

        // Held, then let go of by walking off: nothing left behind.
        await Activate(mobUid, padUid);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.EqualTo(1), "a shimmer while it is held"));

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(mobUid, testMap.GridCoords.Offset(new Vector2(5, 0))));
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.Zero, "gone when the hold is cancelled"));

        // Held to the end.
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetCoordinates(mobUid, testMap.GridCoords);
            SEntMan.EnsureComponent<KsRaidChargeShimmerComponent>(padUid).Effects = _effects;
        });
        await Activate(mobUid, padUid);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.EqualTo(1), "a shimmer again on the next hold"));

        var seconds = (float) SEntMan.GetComponent<KsRaidDeployPadComponent>(padUid).DeployDelay.TotalSeconds;
        await KsRaidTestHelpers.RunUntil(Pair, () => Count() == 0, seconds * 2f + 2f);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.Zero, "gone when the hold completes"));
    }

    [Test]
    public async Task ShimmerGoesWhenTheHolderIsDeleted()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid padUid = default, mobUid = default, otherUid = default;
        await Server.WaitPost(() =>
        {
            padUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.PadId, testMap.GridCoords);
            mobUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.MobId, testMap.GridCoords);
            otherUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.MobId, testMap.GridCoords);
            SEntMan.EnsureComponent<KsRaidChargeShimmerComponent>(padUid).Effects = _effects;
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, KsRaidTestPrototypes.Ids.LongRuleId);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, 120f);

        await Activate(mobUid, padUid);
        await Activate(otherUid, padUid);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.EqualTo(1), "one shimmer for two holders"));

        await Server.WaitPost(() => SEntMan.DeleteEntity(mobUid));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.EqualTo(1), "kept while another still holds on"));

        await Server.WaitPost(() => SEntMan.DeleteEntity(otherUid));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(Count(), Is.Zero, "gone when the last holder is deleted"));
    }

    private async Task Activate(EntityUid userUid, EntityUid targetUid)
    {
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(userUid, targetUid), Is.True);
        });
    }

    private int Count()
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out _, out var meta))
        {
            if (meta.EntityPrototype?.ID == _shimmer.Id)
                count++;
        }

        return count;
    }
}
