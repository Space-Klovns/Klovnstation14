#nullable enable
using System.Collections.Generic;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Specific;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A target can be deleted while the path to it is being found. An operator that throws for it costs the NPC its
///         whole HTN component.
/// </summary>
[TestOf(typeof(HTNOperator))]
public sealed class KsNpcPlanTargetDeletedTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string RangeKey = "KsTestRange";
    private const string TargetKey = "KsTestTarget";
    private const string NearbyKey = "KsTestNearby";
    private const string MoveKey = "KsTestMove";

    private readonly EntProtoId _bot = "KsTestPlanTargetBot";
    private readonly EntProtoId _patient = "KsTestPlanTargetPatient";
    private readonly EntProtoId _marker = "KsTestPlanTargetMarker";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestPlanTargetBot
  components:
  - type: Medibot
    treatments:
      Alive:
        reagent: Water
        quantity: 5

- type: entity
  id: KsTestPlanTargetPatient
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 100
        layer:
        - MobLayer
  - type: MobState
    allowedStates:
    - Alive
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: InjectableSolution
  - type: Emagged

- type: entity
  id: KsTestPlanTargetMarker
  components:
  - type: PointLight
";

    [Test]
    public async Task PickAccessibleComponentSurvivesIt([Values] bool deleted)
    {
        await PlanAsync(new PickAccessibleComponentOperator { Component = "MobState", RangeKey = RangeKey, TargetKey = MoveKey, TargetEntity = TargetKey }, deleted);
    }

    [Test]
    public async Task PickNearbyInjectableSurvivesIt([Values] bool deleted)
    {
        await PlanAsync(new PickNearbyInjectableOperator { RangeKey = RangeKey, TargetKey = TargetKey, TargetMoveKey = MoveKey }, deleted);
    }

    [Test]
    public async Task PickEntityNearMobSurvivesIt([Values] bool deleted)
    {
        await PlanAsync(CreateNearMobOperator(), deleted);
    }

    /// <summary>
    ///     The entity near the mob is as much a part of the plan as the mob.
    /// </summary>
    [Test]
    public async Task PickEntityNearMobPicksNoDeletedEntity()
    {
        await PlanAsync(CreateNearMobOperator(), deleted: true, deleteNearby: true);
    }

    private static PickEntityNearMobOperator CreateNearMobOperator()
    {
        return new PickEntityNearMobOperator
        {
            RangeKey = RangeKey,
            MobRangeKey = RangeKey,
            TargetKey = TargetKey,
            NearbyEntityTargetKey = NearbyKey,
            TargetMoveKey = MoveKey,
            Whitelist = new() { Components = ["PointLight"] },
        };
    }

    /// <summary>
    ///     Plans for a bot with one patient, a few tiles away. With nothing deleted the plan must find the patient, or the
    ///         other cases would prove nothing.
    /// </summary>
    private async Task PlanAsync(HTNOperator taskOperator, bool deleted, bool deleteNearby = false)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid gridUid = default, botUid = default, patientUid = default, markerUid = default;
        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), testMap.MapId, testMap.Grid,
                new Vector2i(0, 0), new Vector2i(12, 4)).Owner;
            botUid = SpawnAt(SEntMan, _bot, gridUid, 1, 2);
            patientUid = SpawnAt(SEntMan, _patient, gridUid, 8, 2);
            markerUid = SpawnAt(SEntMan, _marker, gridUid, 9, 2);
        });
        await Pair.RunTicksSync(90); // navmesh

        Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;
        await Server.WaitAssertion(() =>
        {
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(taskOperator, oneOff: true);
            taskOperator.Initialize(SEntMan.EntitySysManager);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, botUid);
            blackboard.SetValue(RangeKey, 10f);
            blackboard.SetValue("TargetList", (IEnumerable<KeyValuePair<EntityUid, float>>)new Dictionary<EntityUid, float> { [patientUid] = 1f });
            planTask = taskOperator.Plan(blackboard, CancellationToken.None);

            Assert.That(planTask.IsCompleted, Is.False, "precondition: a path is being looked for");
            if (deleted)
                SEntMan.DeleteEntity(deleteNearby ? markerUid : patientUid);
        });

        for (var i = 0; i < 300 && !planTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(planTask.Exception, Is.Null, "the plan threw");
        Assert.That(planTask.IsCompletedSuccessfully, "the plan never finished");
        var (valid, effects) = await planTask;
        Assert.That(valid, Is.EqualTo(!deleted));
        if (!deleted)
            Assert.That(effects![TargetKey], Is.EqualTo(patientUid));
    }
}
