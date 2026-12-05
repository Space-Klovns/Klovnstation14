#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.FieldCommander;
using Content.Server._KS14.FieldCommander;
using Content.Server._KS14.NPC.Perception;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The see-through fix for hunts, plans and pushes leaves the Field Commander's stuck recovery as it was: a unit boxed
///         in, seeing a defender through the glass side of its box and unable to shoot it, is still excused from being
///         stuck, as one in a fight. The same unit seeing nobody is found stuck.
/// </summary>
[TestOf(typeof(KsFieldCommanderRuleSystem))]
public sealed class KsNpcSeeThroughFieldCommanderTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const int HalfExtent = 20;

    private static readonly Vector2i Box = new(-8, 0);

    /// <summary>
    ///     How far east of the box the defender stands: beyond the rule's stuck contact range, so that only the unit's
    ///         own sight of it can excuse it.
    /// </summary>
    private const int DefenderOffset = 4;

    private readonly EntProtoId _seeingRule = "KsTestSeeThroughFcRule";
    private readonly EntProtoId _blindRule = "KsTestSeeThroughFcBlindRule";
    private readonly EntProtoId _defender = "KsTestSeeThroughFcDefender";
    private readonly EntProtoId _objective = "KsTestSeeThroughFcObjective";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobNanoTrasen
  id: KsTestSeeThroughFcDefender
  components:
  - type: ScenarioFactionMember
    id: Nanotrasen

- type: entity
  id: KsTestSeeThroughFcObjective
  components:
  - type: ScenarioObjective
    factionId: Nanotrasen

# Sees, and is hostile to, the defender.
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsTestSeeThroughFcUnit

# Sees nothing.
- type: entity
  id: KsTestSeeThroughFcBlindUnit
  components:
  - type: MobState
  - type: NpcSensors

- type: entity
  parent: BaseGameRule
  id: KsTestSeeThroughFcRule
  components:
  - type: KsFieldCommanderRule
    minSpawnDistance: 12
    maxSpawnDistance: 18
    minDefenderDistance: 2
    minPodDefenderDistance: 2
    minPodObjectiveDistance: 12
    defenderSightRange: 12
    maxAlive: 1
    maxAlivePerDefender: 0
    hardMaxAlive: 1
    orderInterval: 0.5
    stuckReorderAfter: 1
    stuckNudgeAfter: 2
    stuckRelocateAfter: 3
    stuckContactRange: 2
    uplinkPrototype: null
    phases:
    - name: ks-fieldcommander-phase-probing
      start: 0
      budget: 1
    assets:
    - entity: KsTestSeeThroughFcUnit
      cost: 1

- type: entity
  parent: KsTestSeeThroughFcRule
  id: KsTestSeeThroughFcBlindRule
  components:
  - type: KsFieldCommanderRule
    assets:
    - entity: KsTestSeeThroughFcBlindUnit
      cost: 1
";

    [TestCase(true)]
    [TestCase(false)]
    public async Task TestUnitSeeingADefenderThroughGlassIsNotStuck(bool seeing)
    {
        var testMap = await Pair.CreateTestMap();
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var boxCentre = new EntityCoordinates(testMap.Grid, new Vector2(Box.X + 0.5f, Box.Y + 0.5f));
        EntityUid ruleUid = default;
        var unitUids = new List<EntityUid>();

        await Server.WaitPost(() =>
        {
            KsFieldCommanderTestHelpers.FillFloor(Server, testMap, HalfExtent);
            SEntMan.SpawnAtPosition(_objective, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            SEntMan.SpawnAtPosition(_defender, new EntityCoordinates(testMap.Grid, Box.X + DefenderOffset + 0.5f, Box.Y + 0.5f));
            ruleUid = KsFieldCommanderTestHelpers.StartRules(Server, seeing ? _seeingRule : _blindRule).CommanderUid;

            // Walls round the box, but glass on the side facing the defender.
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    if (x != 0 || y != 0)
                        SpawnAt(SEntMan, x == 1 ? TestWindow : TestWall, testMap.Grid.Owner, Box.X + x, Box.Y + y);
                }
            }
        });

        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
        {
            SEntMan.System<KsFieldCommanderRuleSystem>().ForceWave((ruleUid, SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid)));
            var query = SEntMan.AllEntityQueryEnumerator<KsFieldCommanderUnitComponent>();
            while (query.MoveNext(out var unitUid, out var unitComponent))
            {
                if (unitComponent.RuleUid != ruleUid)
                    continue;

                unitUids.Add(unitUid);
                transformSystem.SetCoordinates(unitUid, boxCentre);
            }
        });

        Assert.That(unitUids, Has.Count.EqualTo(1), "the wave should have sent one unit");
        var unitUid = unitUids[0];

        var relocateSeconds = 0f;
        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            relocateSeconds = (float) (ruleComponent.StuckRelocateAfter + ruleComponent.OrderInterval * 3).TotalSeconds;
        });

        var worstStage = KsFieldCommanderStuckStage.None;
        var everSeen = false;
        for (var i = 0; i < 10; i++)
        {
            await RunSeconds(relocateSeconds / 10f);
            await Server.WaitPost(() =>
            {
                if (SEntMan.TryGetComponent<KsFieldCommanderUnitComponent>(unitUid, out var unitComponent) && unitComponent.StuckStage > worstStage)
                    worstStage = unitComponent.StuckStage;

                everSeen |= SEntMan.System<NpcPerceptionSystem>().InCombatContact(unitUid);
            });
        }

        await Server.WaitAssertion(() =>
        {
            if (!seeing)
            {
                Assert.That(worstStage, Is.Not.EqualTo(KsFieldCommanderStuckStage.None), "control: a unit boxed in and seeing nobody should be found stuck");
                return;
            }

            Assert.That(everSeen, "the test needs the unit to see the defender through the glass");
            Assert.That(worstStage, Is.EqualTo(KsFieldCommanderStuckStage.None),
                "a unit seeing a defender it cannot shoot is still excused as one in a fight, as before");
        });
    }
}
