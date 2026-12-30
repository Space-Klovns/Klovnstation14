#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Devices;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Pinpointer;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Pinpointer;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The beacon locator's mode: "reliable" looks only for points that ask nothing of whoever uses them, "any" for
///         every live point, a conditional one nearer than the reliable included. The points are test ones, laid far out
///         on the raid map where none of the raid's own is near, so which is nearest is not left to the raid's draw.
///         Mechanism test, the mode set directly and through the verb.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidPinpointerSystem))]
public sealed class KsRaidPinpointerModeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: PinpointerBase
  id: KsTestRaidModeLocator
  components:
  - type: KsRaidPinpointer
    retargetInterval: 0.25

- type: entity
  parent: KsRaidExtractionBeacon
  id: KsTestRaidModeConditionalPoint
  components:
  - type: Transform
    anchored: false
  - type: KsExtractionPoint
    condition: ks-extraction-condition-toll

- type: entity
  parent: KsRaidExtractionBeacon
  id: KsTestRaidModeReliablePoint
  components:
  - type: Transform
    anchored: false
";

    private readonly EntProtoId _locator = "KsTestRaidModeLocator";
    private readonly EntProtoId _conditionalPoint = "KsTestRaidModeConditionalPoint";
    private readonly EntProtoId _reliablePoint = "KsTestRaidModeReliablePoint";
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     Far past anything the raid generates.
    /// </summary>
    private const float FarAway = 5000f;

    private EntityUid _locatorUid;
    private EntityUid _conditionalUid;
    private EntityUid _reliableUid;

    /// <summary>
    ///     An open raid, a switched-on locator far out on its map, a conditional point 1 tile from it and a reliable one 3.
    /// </summary>
    private async Task SetUp()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitPost(() =>
        {
            var raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var mapId = SEntMan.GetComponent<TransformComponent>(raidMapUid).MapID;
            var origin = new MapCoordinates(new Vector2(FarAway, FarAway), mapId);

            _locatorUid = SEntMan.SpawnEntity(_locator, origin);
            _conditionalUid = SEntMan.SpawnEntity(_conditionalPoint, new MapCoordinates(origin.Position + new Vector2(1f, 0f), mapId));
            _reliableUid = SEntMan.SpawnEntity(_reliablePoint, new MapCoordinates(origin.Position + new Vector2(0f, 3f), mapId));

            Assert.That(Server.System<PinpointerSystem>().TogglePinpointer(_locatorUid), Is.True, "precondition: it switches on");
        });

        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_conditionalUid).Live, Is.True, "precondition: the conditional point is live");
            Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_reliableUid).Live, Is.True, "precondition: the reliable point is live");
            Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_conditionalUid).Reliable, Is.False, "precondition: the conditional point has a condition");
            Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_reliableUid).Reliable, Is.True, "precondition: the reliable point asks nothing");
        });
    }

    private async Task<bool> WaitForTarget(EntityUid? expected)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, 4f);
        for (var tick = 0; tick < capTicks; tick++)
        {
            if (SEntMan.GetComponent<PinpointerComponent>(_locatorUid).Target == expected)
                return true;

            await Pair.RunTicksSync(1);
        }

        return SEntMan.GetComponent<PinpointerComponent>(_locatorUid).Target == expected;
    }

    /// <summary>
    ///     The locator's mode verb, "Set to: ...", naming the mode it would switch to.
    /// </summary>
    private static bool IsModeVerb(Verb verb, string mode)
    {
        return verb.Text.StartsWith("Set to:", StringComparison.Ordinal) && verb.Text.Contains(mode, StringComparison.OrdinalIgnoreCase);
    }

    [Test]
    public async Task ModeChoosesWhichBeaconIsTargeted()
    {
        await SetUp();

        Assert.That(SEntMan.GetComponent<KsRaidPinpointerComponent>(_locatorUid).Mode, Is.EqualTo(KsRaidPinpointerMode.Reliable), "it starts looking for reliable exits");
        Assert.That(await WaitForTarget(_reliableUid), Is.True, "reliable: it passes the nearer conditional point by");

        await Server.WaitPost(() => Server.System<KsRaidPinpointerSystem>().SetMode((_locatorUid, SEntMan.GetComponent<KsRaidPinpointerComponent>(_locatorUid)), KsRaidPinpointerMode.Any));
        Assert.That(await WaitForTarget(_conditionalUid), Is.True, "any: the nearest live point counts, a conditional one too");

        await Server.WaitPost(() => Server.System<KsRaidPinpointerSystem>().SetMode((_locatorUid, SEntMan.GetComponent<KsRaidPinpointerComponent>(_locatorUid)), KsRaidPinpointerMode.Reliable));
        Assert.That(await WaitForTarget(_reliableUid), Is.True, "reliable again: back to the one that asks nothing");

        await AssertTheVerbIsTheCarriers();
    }

    /// <summary>
    ///     The verb is there only for whoever carries the locator, switches the mode back and forth, and names the mode it
    ///         would switch to.
    /// </summary>
    private async Task AssertTheVerbIsTheCarriers()
    {
        EntityUid userUid = default;
        await Server.WaitPost(() =>
        {
            userUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.HumanPrototype, SEntMan.GetComponent<TransformComponent>(_locatorUid).Coordinates);
        });

        var verbSystem = Server.System<SharedVerbSystem>();
        await Server.WaitAssertion(() =>
        {
            var verbs = verbSystem.GetLocalVerbs(_locatorUid, userUid, typeof(AlternativeVerb), force: true);
            Assert.That(verbs.Any(verb => IsModeVerb(verb, "any")), Is.False,
                "lying on the floor, its mode is not the user's to switch");
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(userUid, _locatorUid), Is.True, "precondition: the user picks it up");

            var verbs = verbSystem.GetLocalVerbs(_locatorUid, userUid, typeof(AlternativeVerb), force: true);
            var modeVerb = verbs.SingleOrDefault(verb => IsModeVerb(verb, "any"));
            Assert.That(modeVerb, Is.Not.Null, "carried, it offers to switch to any exit");

            verbSystem.ExecuteVerb(modeVerb!, userUid, _locatorUid);
            Assert.That(SEntMan.GetComponent<KsRaidPinpointerComponent>(_locatorUid).Mode, Is.EqualTo(KsRaidPinpointerMode.Any), "the verb switches it");

            var back = verbSystem.GetLocalVerbs(_locatorUid, userUid, typeof(AlternativeVerb), force: true)
                .SingleOrDefault(verb => IsModeVerb(verb, "reliable"));
            Assert.That(back, Is.Not.Null, "now it offers to switch back");

            verbSystem.ExecuteVerb(back!, userUid, _locatorUid);
            Assert.That(SEntMan.GetComponent<KsRaidPinpointerComponent>(_locatorUid).Mode, Is.EqualTo(KsRaidPinpointerMode.Reliable), "the verb switches it back");
        });
    }
}
