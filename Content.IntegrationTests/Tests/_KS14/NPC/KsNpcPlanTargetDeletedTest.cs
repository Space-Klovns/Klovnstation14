#nullable enable
using System.Collections.Generic;
using System.Threading;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Specific;
using Content.Server._Goobstation.NPC.HTN.PrimitiveTasks.Operators.Specific;
using Content.Shared.DeviceLinking;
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
    private readonly EntProtoId _workBot = "KsTestPlanTargetWorkBot";
    private readonly EntProtoId _machine = "KsTestPlanTargetMachine";
    private readonly EntProtoId _item = "KsTestPlanTargetItem";

    private const string SourcePort = "Pressed";
    private const string SinkPort = "Toggle";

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

- type: entity
  id: KsTestPlanTargetWorkBot
  components:
  - type: Hands
    hands:
      hand:
        location: Middle
    sortedHands:
    - hand
  - type: ComplexInteraction
  - type: Fillbot
  - type: Plantbot
  - type: Weldbot
  - type: Emagged
  - type: DeviceLinkSource
    ports:
    - Pressed

- type: entity
  id: KsTestPlanTargetMachine
  components:
  - type: Damageable
  - type: Repairable
  - type: PlantHolder
    waterLevel: 0
  - type: DeviceLinkSink
    ports:
    - Toggle

- type: entity
  parent: BaseItem
  id: KsTestPlanTargetItem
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

    /// <summary>
    ///     Whichever of two mobs is looked at first, it being gone leaves the other.
    /// </summary>
    [Test]
    public async Task PickEntityNearMobPicksTheMobThatIsLeft([Values] bool deleteFirst)
    {
        var (gridUid, botUid) = await SpawnBotAsync(_bot);
        EntityUid firstUid = default, secondUid = default;
        await Server.WaitPost(() =>
        {
            firstUid = SpawnAt(SEntMan, _patient, gridUid, 7, 2);
            secondUid = SpawnAt(SEntMan, _patient, gridUid, 9, 2);
            SpawnAt(SEntMan, _marker, gridUid, 8, 1);
            SpawnAt(SEntMan, _marker, gridUid, 8, 3);
        });

        var (deletedUid, leftUid) = deleteFirst ? (firstUid, secondUid) : (secondUid, firstUid);
        var (valid, effects) = await PlanAsync(CreateNearMobOperator(), botUid, deletedUid, deletedUid);
        Assert.That(valid, "the other mob was not tried");
        Assert.That(effects![TargetKey], Is.EqualTo(leftUid));
    }

    [Test]
    public async Task FindLinkedMachineSurvivesIt([Values] bool deleted)
    {
        await PlanAsync(new FindLinkedMachineOperator { RangeKey = RangeKey, TargetKey = TargetKey, TargetMoveKey = MoveKey }, deleted, bot: _workBot, target: _machine);
    }

    [Test]
    public async Task PickNearbyFillableItemSurvivesIt([Values] bool deleted)
    {
        await PlanAsync(new PickNearbyFillableItemOperator { RangeKey = RangeKey, TargetKey = TargetKey, TargetMoveKey = MoveKey }, deleted, bot: _workBot, target: _item);
    }

    [Test]
    public async Task PickNearbyServicableHydroponicsTraySurvivesIt([Values] bool deleted)
    {
        await PlanAsync(new PickNearbyServicableHydroponicsTrayOperator { RangeKey = RangeKey, TargetKey = TargetKey, TargetMoveKey = MoveKey }, deleted, bot: _workBot, target: _machine);
    }

    [Test]
    public async Task PickNearbyWeldableSurvivesIt([Values] bool deleted)
    {
        await PlanAsync(new PickNearbyWeldableOperator { RangeKey = RangeKey, TargetKey = TargetKey, TargetMoveKey = MoveKey }, deleted, bot: _workBot, target: _machine);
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
    ///     Plans for a bot with one target, a few tiles away, that is linked to it if it can be, or to another machine.
    ///         With nothing deleted the plan must find the target, or the other cases would prove nothing.
    /// </summary>
    private async Task PlanAsync(HTNOperator taskOperator, bool deleted, bool deleteNearby = false, EntProtoId? bot = null, EntProtoId? target = null)
    {
        var (gridUid, botUid) = await SpawnBotAsync(bot ?? _bot);
        EntityUid targetUid = default, markerUid = default;
        await Server.WaitPost(() =>
        {
            targetUid = SpawnAt(SEntMan, target ?? _patient, gridUid, 8, 2);
            markerUid = SpawnAt(SEntMan, _marker, gridUid, 9, 2);
            if (!SEntMan.HasComponent<DeviceLinkSourceComponent>(botUid))
                return;

            var sinkUid = SEntMan.HasComponent<DeviceLinkSinkComponent>(targetUid) ? targetUid : SpawnAt(SEntMan, _machine, gridUid, 3, 0);
            SEntMan.System<SharedDeviceLinkSystem>().SaveLinks(null, botUid, sinkUid, [(SourcePort, SinkPort)]);
        });

        var (valid, effects) = await PlanAsync(taskOperator, botUid, targetUid, deleted ? deleteNearby ? markerUid : targetUid : null);
        Assert.That(valid, Is.EqualTo(!deleted));
        if (!deleted)
            Assert.That(effects![TargetKey], Is.EqualTo(targetUid));
    }

    private async Task<(EntityUid Grid, EntityUid Bot)> SpawnBotAsync(EntProtoId bot)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid gridUid = default, botUid = default;
        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), testMap.MapId, testMap.Grid,
                new Vector2i(0, 0), new Vector2i(12, 4)).Owner;
            botUid = SpawnAt(SEntMan, bot, gridUid, 1, 2);
        });
        return (gridUid, botUid);
    }

    /// <param name="deletedUid">What is deleted while the first path is being looked for.</param>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanAsync(HTNOperator taskOperator, EntityUid botUid, EntityUid listedUid, EntityUid? deletedUid)
    {
        await Pair.RunTicksSync(90); // navmesh

        Task<(bool Valid, Dictionary<string, object>? Effects)> planTask = default!;
        await Server.WaitAssertion(() =>
        {
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(taskOperator, oneOff: true);
            taskOperator.Initialize(SEntMan.EntitySysManager);

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, botUid);
            blackboard.SetValue(RangeKey, 10f);
            blackboard.SetValue("TargetList", (IEnumerable<KeyValuePair<EntityUid, float>>)new Dictionary<EntityUid, float> { [listedUid] = 1f });
            planTask = taskOperator.Plan(blackboard, CancellationToken.None);

            Assert.That(planTask.IsCompleted, Is.False, "precondition: a path is being looked for");
            SEntMan.DeleteEntity(deletedUid);
        });

        for (var i = 0; i < 300 && !planTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(planTask.Exception, Is.Null, "the plan threw");
        Assert.That(planTask.IsCompletedSuccessfully, "the plan never finished");
        return await planTask;
    }
}
