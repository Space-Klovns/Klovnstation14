using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A line about a hostile is said once while it stays in sight, however often the task comes round
///         (<see cref="SpeakOperator.KsSightingKey"/>).
/// </summary>
public sealed class KsNpcContactLineTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestPrototypes]
    private const string Prototypes = @"
- type: utilityQuery
  id: KsContactLineTestTargets
  query:
  - !type:PerceivedContactsQuery
  considerations:
  - !type:TargetInLOSCon
    curve: !type:BoolCurve

- type: htnCompound
  id: KsContactLineTestRoot
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:UtilityOperator
        proto: KsContactLineTestTargets
    - !type:HTNPrimitiveTask
      operator: !type:SpeakOperator
        cooldown: 0.5
        cooldownID: KsContactLineTestCooldown
        ksSightingKey: Target
        speech: !type:SingleSpeakOperatorSpeech
          line: ks-contact-line-test

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsContactLineTestMob
  components:
  - type: Speech
  - type: HTN
    enabled: true
    rootTask:
      task: KsContactLineTestRoot
";

    /// <summary>
    ///     Perception forgets a deleted hostile on its next update. Until then a query must not be handed it.
    /// </summary>
    [Test]
    public async Task TestADeletedContactIsNoTarget()
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();

        // All in one go, so that perception has no update of its own in which to forget it.
        await Pair.Server.WaitAssertion(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            var npcUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            var hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 3, 0);
            var perceptionSystem = entManager.System<NpcPerceptionSystem>();
            var utilitySystem = entManager.System<NPCUtilitySystem>();
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, npcUid);

            perceptionSystem.UpdateNow(npcUid);
            Assert.That(utilitySystem.GetEntities(blackboard, "KsContactLineTestTargets").Entities.Keys, Does.Contain(hostileUid),
                "the test needs it to be a target while it is there");

            entManager.DeleteEntity(hostileUid);
            Assert.That(perceptionSystem.TryGetContact(npcUid, hostileUid, out _), "the test needs it still remembered");
            Assert.That(utilitySystem.GetEntities(blackboard, "KsContactLineTestTargets").Entities, Is.Empty);
        });
    }

    [Test]
    public async Task TestSaidOncePerSighting()
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var speechSystem = entManager.System<KsNpcSpeechProbeSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, npcUid = default, hostileUid = default;

        await Pair.Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 3, 0);
            npcUid = SpawnAt(entManager, "KsContactLineTestMob", gridUid, 0, 0);
            speechSystem.Lines.Clear();
            entManager.System<NPCSystem>().WakeNPC(npcUid, entManager.GetComponent<HTNComponent>(npcUid));
        });

        // Many times the cooldown.
        await Pair.RunSeconds(5f);
        Assert.That(CountLines(), Is.EqualTo(1), "one line for the hostile that has been in sight all along");

        await Pair.Server.WaitPost(() =>
        {
            entManager.DeleteEntity(hostileUid);
            SpawnAt(entManager, NanoTrasenMob, gridUid, 3, 0);
        });

        await Pair.RunSeconds(5f);
        Assert.That(CountLines(), Is.EqualTo(2), "and one more for another");

        int CountLines()
        {
            return speechSystem.Lines.FindAll(line => line.Source == npcUid).Count;
        }
    }
}
