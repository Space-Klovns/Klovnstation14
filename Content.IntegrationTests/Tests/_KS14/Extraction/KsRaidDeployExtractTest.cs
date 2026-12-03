#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Going into a raid through the deploy pad and coming back through an extraction point. Mechanism tests, on the
///         test rule, pad and beacon; the return point is the real marker, as it has no settings.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidDeployPadSystem))]
public sealed class KsRaidDeployExtractTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _pad = KsRaidTestPrototypes.Ids.PadId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;

    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";

    /// <summary>
    ///     Game time generation may take, every attempt included; generous rather than tuned.
    /// </summary>
    private const float GenerationCapSeconds = 120f;

    [Test]
    public async Task DeployLandsOnInsertionAndBeaconReturns()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var testMap = await Pair.CreateTestMap();
        EntityUid returnPointUid = default, padUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            returnPointUid = SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            padUid = SEntMan.SpawnEntity(_pad, testMap.GridCoords);
            mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        var raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;

        // In through the pad.
        await Activate(mobUid, padUid);
        var deploySeconds = (float) SEntMan.GetComponent<KsRaidDeployPadComponent>(padUid).DeployDelay.TotalSeconds;
        await RunUntil(() => MapOf(mobUid) == raidMapUid, deploySeconds * 2f + 2f);

        await Server.WaitAssertion(() =>
        {
            var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(raidMapUid);
            Assert.That(MapOf(mobUid), Is.EqualTo(raidMapUid), "the pad should send the mob into the raid");
            Assert.That(raidMap.InsertionTiles, Does.Contain(TileOf(raidMap.GridUid, mobUid)), "the mob should land on an insertion tile");

            var deployed = probe.Records.Where(record => record.Kind == KsRaidEventKind.Deployed).ToList();
            Assert.That(deployed, Has.Count.EqualTo(1), "one deployment should be announced");
            Assert.That(deployed[0].MobUid, Is.EqualTo(mobUid));
            Assert.That(deployed[0].MapUid, Is.EqualTo(raidMapUid));
            Assert.That(deployed[0].MobMapUid, Is.EqualTo(raidMapUid), "the mob should already be in the raid when it is announced");
        });

        // Out through a beacon.
        EntityUid beaconUid = default;
        await Server.WaitPost(() =>
        {
            beaconUid = SEntMan.GetComponent<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
            Server.System<SharedTransformSystem>().SetCoordinates(mobUid, SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates);
        });

        await Pair.RunTicksSync(1);
        await Activate(mobUid, beaconUid);
        var extractSeconds = (float) SEntMan.GetComponent<KsExtractionPointComponent>(beaconUid).ExtractDelay.TotalSeconds;
        await RunUntil(() => MapOf(mobUid) != raidMapUid, extractSeconds * 2f + 2f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(mobUid), Is.EqualTo(testMap.MapUid), "the beacon should take the mob to the return point's map");

            var transformSystem = Server.System<SharedTransformSystem>();
            var mobPosition = transformSystem.GetWorldPosition(mobUid);
            var returnPosition = transformSystem.GetWorldPosition(returnPointUid);
            Assert.That((mobPosition - returnPosition).Length(), Is.LessThan(0.01f), "the mob should stand on the return point");

            var extracted = probe.Records.Where(record => record.Kind == KsRaidEventKind.Extracted).ToList();
            Assert.That(extracted, Has.Count.EqualTo(1), "one extraction should be announced");
            Assert.That(extracted[0].MobUid, Is.EqualTo(mobUid));
            Assert.That(extracted[0].MobMapUid, Is.EqualTo(testMap.MapUid), "the mob should already be back when it is announced");

            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Extractions, Is.EqualTo(1));
        });
    }

    /// <summary>
    ///     The pad refuses outright, starting nothing, while no raid is open: while one is made, and while one closes.
    /// </summary>
    [Test]
    public async Task PadClosedOutsideActive()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var testMap = await Pair.CreateTestMap();
        EntityUid padUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            padUid = SEntMan.SpawnEntity(_pad, testMap.GridCoords);
            mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        var deploySeconds = (float) SEntMan.GetComponent<KsRaidDeployPadComponent>(padUid).DeployDelay.TotalSeconds;

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await Pair.RunTicksSync(1);
        Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Generating), "precondition: the raid is being made");

        await AssertRefused(mobUid, padUid, testMap.MapUid, "while the raid is being made");

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid))));
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Collapsing, 5f);

        await AssertRefused(mobUid, padUid, testMap.MapUid, "while the raid closes");

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, deploySeconds * 2f + 1f));

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(mobUid), Is.EqualTo(testMap.MapUid), "the mob should never have left");
            Assert.That(probe.Records.Any(record => record.Kind == KsRaidEventKind.Deployed), Is.False, "nobody should have been deployed");
        });
    }

    private async Task AssertRefused(EntityUid mobUid, EntityUid padUid, EntityUid homeMapUid, string when)
    {
        await Activate(mobUid, padUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(mobUid).DoAfters, Is.Empty, $"the pad should start nothing {when}");
            Assert.That(MapOf(mobUid), Is.EqualTo(homeMapUid), $"the mob should stay {when}");
        });
    }

    private async Task Activate(EntityUid userUid, EntityUid targetUid)
    {
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(userUid, targetUid), Is.True,
                $"activating {SEntMan.ToPrettyString(targetUid)} should be handled");
        });
    }

    /// <summary>
    ///     Runs ticks until <paramref name="condition"/> holds, for at most <paramref name="capSeconds"/> of game time.
    /// </summary>
    private async Task RunUntil(Func<bool> condition, float capSeconds)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, capSeconds);
        for (var tick = 0; tick < capTicks; tick++)
        {
            var done = false;
            await Server.WaitPost(() => done = condition());
            if (done)
                return;

            await Pair.RunTicksSync(1);
        }
    }

    private EntityUid? MapOf(EntityUid uid)
    {
        return SEntMan.GetComponent<TransformComponent>(uid).MapUid;
    }

    private Vector2i TileOf(EntityUid gridUid, EntityUid uid)
    {
        var grid = SEntMan.GetComponent<MapGridComponent>(gridUid);
        return Server.System<SharedMapSystem>().TileIndicesFor(gridUid, grid, SEntMan.GetComponent<TransformComponent>(uid).Coordinates);
    }
}
