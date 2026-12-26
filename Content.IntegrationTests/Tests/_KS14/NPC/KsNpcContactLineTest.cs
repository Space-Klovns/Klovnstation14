using Content.IntegrationTests.Fixtures;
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
