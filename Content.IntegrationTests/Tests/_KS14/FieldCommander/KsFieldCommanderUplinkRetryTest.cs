#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.FieldCommander;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.FieldCommander;

/// <summary>
///     An uplink that finds nowhere to land as its phase begins is tried again, since without one the defenders have
///         nothing to win the round over.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFieldCommanderRuleSystem))]
public sealed class KsFieldCommanderUplinkRetryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId NanotrasenObjective = "KsScenarioObjectiveNanotrasen";

    // Ids that exist only in the test prototypes below.
    private readonly EntProtoId _rule = "KsTestFcUplinkRetryRule";
    private readonly EntProtoId _defender = "KsTestFcUplinkRetryDefender";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFcUplinkRetryDefender
  components:
  - type: MobState
  - type: ScenarioFactionMember
    id: Nanotrasen

# Sends no waves, and lands the uplink nowhere on the test's floor while a defender stands on it.
- type: entity
  parent: BaseGameRule
  id: KsTestFcUplinkRetryRule
  components:
  - type: KsFieldCommanderRule
    minSpawnDistance: 6
    maxSpawnDistance: 14
    minDefenderDistance: 100
    defenderSightRange: 1
    safeZoneRadius: 1
    orderInterval: 1
    uplinkPrototype: KsFieldCommandUplink
    briefingAnnouncement: null
    phases:
    - name: ks-fieldcommander-phase-final
      start: 0
      deployUplink: true
";

    [Test]
    public async Task UplinkWithNowhereToLandIsTriedAgain()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid ruleUid = default;
        EntityUid defenderUid = default;

        await server.WaitPost(() =>
        {
            KsFieldCommanderTestHelpers.FillFloor(server, testMap, halfExtent: 20);
            server.EntMan.SpawnAtPosition(NanotrasenObjective, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            defenderUid = server.EntMan.SpawnAtPosition(_defender, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            ruleUid = KsFieldCommanderTestHelpers.StartRules(server, _rule).CommanderUid;
        });
        await Pair.RunTicksSync(5);

        KsFieldCommanderRuleComponent component = default!;
        await server.WaitAssertion(() =>
        {
            component = server.EntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            Assert.That(component.PhaseIndex, Is.EqualTo(0), "precondition: the uplink's phase has begun");
            Assert.That(component.UplinkUid, Is.Null, "precondition: with a defender in the way, the uplink found nowhere to land");

            server.System<SharedTransformSystem>().SetMapCoordinates(defenderUid, new MapCoordinates(new Vector2(500f, 0f), testMap.MapId));
        });

        for (var i = 0; i < 10 && component.UplinkUid == null; i++)
            await RunSeconds((float)component.OrderInterval.TotalSeconds);

        Assert.That(component.UplinkUid, Is.Not.Null, "the uplink never landed, though there was room for it");
    }
}
