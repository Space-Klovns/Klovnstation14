#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Recovery;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     Breaking off hurt (<see cref="KsNpcSurviveSystem"/>): due only past the fraction and only with the settings, a hold that
///         only its time ends, a drawn hold time, and no second break-off until the re-arm is up. A raid scavenger hurt that
///         badly gets out of its hostile's sight and holds; without the settings it fights on. The operatives' branch is in
///         <see cref="KsOperativeHtnRootTest"/>.
/// </summary>
public sealed class KsNpcSurviveTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";
    private static readonly EntProtoId WallPrototype = "WallSolid";

    private readonly string _surviveMob = "KsSurviveTestMob";
    private readonly string _drawOnlyMob = "KsSurviveTestMobDrawOnly";
    private readonly string _shortHoldMob = "KsSurviveTestMobShortHold";
    private readonly string _rangedHoldMob = "KsSurviveTestMobRangedHold";

    // The module's.
    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    // Critical at 100, by KsSquadTestMobSyndicate. The short hold's NpcRecovery would end a wait for meds at once at any damage
    //      below 90: a hold must not end that way.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSurviveTestMob
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      breakOffFraction: 0.5
      minHoldTime: 1000
      maxHoldTime: 1000
      rearmTime: 1000

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSurviveTestMobDrawOnly
  components:
  - type: KsNpcFairness
    draw:
      time: 0

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSurviveTestMobShortHold
  components:
  - type: NpcRecovery
    recoveredFraction: 0.1
    maxDuration: 1000
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      breakOffFraction: 0.5
      minHoldTime: 1
      maxHoldTime: 1
      rearmTime: 2

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSurviveTestMobRangedHold
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      breakOffFraction: 0.5
      minHoldTime: 100
      maxHoldTime: 200

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsSurviveTestMobSearchRetry
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      breakOffFraction: 0.5
      coverSearchRetryTime: 3

# The raid scavengers' break-off branch with the optional cover search stood in for: its key is missing (no spot found), or
#   a SetFloatOperator wrote it (a spot found). The back-off runs only without it, the move only with it. Branch 1 is the
#   fight on.
- type: htnCompound
  id: KsSurviveTestNoCoverRoot
  branches:
  - preconditions:
    - !type:BreakOffDuePrecondition
    tasks:
    - !type:HTNPrimitiveTask
      optional: true
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsSurviveTestSpot
        inverted: true
      operator: !type:BackOffCoverSearchOperator
    - !type:HTNPrimitiveTask
      optional: true
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsSurviveTestSpot
      operator: !type:NoOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator

- type: htnCompound
  id: KsSurviveTestCoverRoot
  branches:
  - preconditions:
    - !type:BreakOffDuePrecondition
    tasks:
    - !type:HTNPrimitiveTask
      operator: !type:SetFloatOperator
        targetKey: KsSurviveTestSpot
        amount: 1
    - !type:HTNPrimitiveTask
      optional: true
      preconditions:
      - !type:KeyExistsPrecondition
        key: KsSurviveTestSpot
        inverted: true
      operator: !type:BackOffCoverSearchOperator
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:NoOperator
";

    /// <summary>
    ///     Due from its fraction of critical damage on, not below it; never for an NPC without the settings, however hurt.
    /// </summary>
    [Test]
    public async Task TestDueOnlyPastTheFractionAndWithTheSettings()
    {
        var (entManager, grid) = await SetUp();
        var surviveSystem = entManager.System<KsNpcSurviveSystem>();

        await Server.WaitAssertion(() =>
        {
            var mobUid = SpawnAt(entManager, _surviveMob, grid, 0, 0);
            var breakOffDamage = BreakOffDamage(entManager, mobUid);

            SetDamage(entManager, mobUid, breakOffDamage - 5f);
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), Is.False, "below its fraction it fights on");

            SetDamage(entManager, mobUid, breakOffDamage + 5f);
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), "past its fraction it should break off");

            foreach (var prototype in new[] { SyndicateMob, _drawOnlyMob })
            {
                var controlUid = SpawnAt(entManager, prototype, grid, 1, 0);
                SetDamage(entManager, controlUid, 95f);
                Assert.That(surviveSystem.IsBreakOffDue(controlUid), Is.False, $"{prototype}, without survive, never breaks off");

                surviveSystem.StartBreakOff(controlUid);
                Assert.That(entManager.System<NpcRecoverySystem>().IsRecovering(controlUid), Is.False,
                    $"{prototype}, without survive, is never held");
            }
        });
    }

    /// <summary>
    ///     A break-off holds it for its hold time, which its health does not cut short, then lets it go. Not due again while it
    ///         holds, nor until its re-arm is up after; then due again, still hurt.
    /// </summary>
    [Test]
    public async Task TestHoldEndsAfterItsTimeAndRearms()
    {
        var (entManager, grid) = await SetUp();
        var surviveSystem = entManager.System<KsNpcSurviveSystem>();
        var recoverySystem = entManager.System<NpcRecoverySystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        EntityUid mobUid = default;
        KsNpcSurviveSettings settings = default!;

        await Server.WaitPost(() =>
        {
            mobUid = SpawnAt(entManager, _shortHoldMob, grid, 0, 0);
            settings = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!;
            SetDamage(entManager, mobUid, BreakOffDamage(entManager, mobUid) + 5f);

            Assert.That(surviveSystem.IsBreakOffDue(mobUid));
            surviveSystem.StartBreakOff(mobUid);
            recoverySystem.UpdateNow();
        });

        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(recoverySystem.IsRecovering(mobUid), "it should hold, though its health is past its NpcRecovery's recoveredFraction");
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), Is.False, "nor break off again while it holds");
        });

        // The hold, and a tick.
        await Pair.RunTicksSync(Ticks(timing, settings.MaxHoldTime) + 1);
        await Server.WaitPost(() => recoverySystem.UpdateNow());
        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(recoverySystem.IsRecovering(mobUid), Is.False, "its hold time up, it should fight again");
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), Is.False, "and not break off again before its re-arm is up");
        });

        await Pair.RunTicksSync(Ticks(timing, settings.RearmTime) + 1);

        await Server.WaitAssertion(() =>
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), "re-armed and still hurt, it should break off again"));
    }

    /// <summary>
    ///     The hold is drawn between its least and most, not fixed at either.
    /// </summary>
    [Test]
    public async Task TestHoldTimeIsDrawnInItsRange()
    {
        var (entManager, grid) = await SetUp();
        var surviveSystem = entManager.System<KsNpcSurviveSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();

        await Server.WaitAssertion(() =>
        {
            var holds = new List<TimeSpan>();
            KsNpcSurviveSettings settings = default!;

            for (var i = 0; i < 8; i++)
            {
                var mobUid = SpawnAt(entManager, _rangedHoldMob, grid, i % 3, i / 3);
                settings = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!;
                SetDamage(entManager, mobUid, BreakOffDamage(entManager, mobUid) + 5f);
                surviveSystem.StartBreakOff(mobUid);
                holds.Add(entManager.GetComponent<NpcRecoveringComponent>(mobUid).EndTime - timing.CurTime);
            }

            Assert.That(holds, Is.All.InRange(settings.MinHoldTime, settings.MaxHoldTime), "every hold within its range");
            Assert.That(holds.Distinct().Count(), Is.GreaterThan(1), "and drawn anew each time");
        });
    }

    /// <summary>
    ///     A raid scavenger hurt past its fraction, in sight of a hostile with a doorway behind it, gets out of the hostile's
    ///         sight and holds. Without its fairness settings it stays and fights. The numbers are the prototype's.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestScavengerBreaksOffHurt(bool survive)
    {
        if (!Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var transformSystem = entManager.System<SharedTransformSystem>();
        var interactionSystem = entManager.System<SharedInteractionSystem>();
        var recoverySystem = entManager.System<NpcRecoverySystem>();
        var map = await Pair.CreateTestMap();
        EntityUid hostileUid = default, scavengerUid = default;
        var startPosition = Vector2.Zero;

        await Server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-6, -10), new Vector2i(14, 10)).Owner;
            GiveGravity(entManager, gridUid);

            // A wall column with a doorway in line with the hostile: hidden floor a few steps behind it.
            for (var y = -9; y <= 9; y++)
            {
                if (y != 0)
                    entManager.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(6.5f, y + 0.5f)));
            }

            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 0, 0);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(hostileUid);

            scavengerUid = entManager.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(5.5f, 0.5f)));
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(scavengerUid).Survive, Is.Not.Null,
                "the scavenger should break off hurt");
            SetDamage(entManager, scavengerUid, BreakOffDamage(entManager, scavengerUid) + 1f);

            if (!survive)
                entManager.RemoveComponent<KsNpcFairnessComponent>(scavengerUid);

            startPosition = transformSystem.GetWorldPosition(scavengerUid);
        });

        var log = new StringBuilder();
        var hidden = false;
        var held = false;

        for (var tick = 0; tick < 600 && !(hidden && held); tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() =>
            {
                var position = transformSystem.GetWorldPosition(scavengerUid);
                hidden |= (position - startPosition).Length() > 1f &&
                    !interactionSystem.InRangeUnobstructed(scavengerUid, hostileUid, range: 40f, collisionMask: CollisionGroup.Opaque);
                held |= recoverySystem.IsRecovering(scavengerUid);

                if (tick % 60 == 0)
                {
                    var plan = entManager.GetComponent<HTNComponent>(scavengerUid).Plan;
                    log.AppendLine($"+{tick}: at {position}, branches {(plan == null ? "none" : string.Join(",", plan.BranchTraversalRecord))}, " +
                        $"hidden {hidden}, held {held}, alive {entManager.System<MobStateSystem>().IsAlive(scavengerUid)}");
                }
            });
        }

        if (survive)
        {
            Assert.That(held, $"hurt, it should break off and hold:\n{log}");
            Assert.That(hidden, $"out of the hostile's sight:\n{log}");
        }
        else
        {
            Assert.That(held, Is.False, $"without its settings it should never hold:\n{log}");
            Assert.That(hidden, Is.False, $"nor leave the hostile's sight:\n{log}");
        }

    }

    /// <summary>
    ///     A search for cover that finds none (its plan backs off and ends) is not repeated until the settings' retry time is up,
    ///         however many times it replans; then it searches, and fails, again. Planning alone backs nothing off: the plan
    ///         has to start. A search that finds a spot backs nothing off.
    /// </summary>
    [Test]
    public async Task TestFailedCoverSearchIsNotRepeatedUntilItsRetryTime()
    {
        var (entManager, grid) = await SetUp();
        var surviveSystem = entManager.System<KsNpcSurviveSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        EntityUid mobUid = default;
        KsNpcSurviveSettings settings = default!;

        await Server.WaitPost(() =>
        {
            mobUid = SpawnAt(entManager, "KsSurviveTestMobSearchRetry", grid, 0, 0);
            settings = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!;
            SetDamage(entManager, mobUid, BreakOffDamage(entManager, mobUid) + 5f);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(Plan("KsSurviveTestNoCoverRoot", mobUid, out _)?.BranchTraversalRecord, Is.EqualTo(new List<int> { 0 }),
                "no spot: the break-off branch still plans, to back off");
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(mobUid).BreakOffSearchReadyAt, Is.EqualTo(TimeSpan.Zero),
                "a plan that has not started backs nothing off");
        });

        var plans = new List<List<int>?>();
        for (var i = 0; i < 3; i++)
        {
            await Server.WaitPost(() => plans.Add(PlanAndStart("KsSurviveTestNoCoverRoot", mobUid)));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(plans[0], Is.EqualTo(new List<int> { 0 }), "no spot: it backs off");
            Assert.That(plans[1], Is.EqualTo(new List<int> { 1 }), "backed off: it fights on");
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(mobUid).BreakOffSearchReadyAt,
                Is.GreaterThan(timing.CurTime), "the failed search should set a retry time");
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), Is.False, "no new search before the retry time");
        });

        // Planned again while the retry time is not up: the branch is not tried, so nothing is pushed further out.
        var readyAt = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).BreakOffSearchReadyAt;
        await Pair.RunTicksSync(Ticks(timing, settings.CoverSearchRetryTime) + 1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), "past the retry time and still hurt, it searches again");
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(mobUid).BreakOffSearchReadyAt, Is.EqualTo(readyAt));
        });

        await Server.WaitPost(() => PlanAndStart("KsSurviveTestNoCoverRoot", mobUid));
        await Server.WaitAssertion(() =>
        {
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(mobUid).BreakOffSearchReadyAt, Is.GreaterThan(readyAt),
                "the second search failed too, and is backed off again");
            Assert.That(surviveSystem.IsBreakOffDue(mobUid), Is.False);
        });

        // A search that finds a spot: the branch plans and nothing is backed off.
        var foundUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            foundUid = SpawnAt(entManager, "KsSurviveTestMobSearchRetry", grid, 1, 0);
            SetDamage(entManager, foundUid, BreakOffDamage(entManager, foundUid) + 5f);
            Assert.That(PlanAndStart("KsSurviveTestCoverRoot", foundUid), Is.EqualTo(new List<int> { 0 }), "a spot found: the branch plans");
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(foundUid).BreakOffSearchReadyAt, Is.EqualTo(TimeSpan.Zero));
            Assert.That(surviveSystem.IsBreakOffDue(foundUid), "nothing backed off");
        });
    }

    /// <summary>
    ///     Plans <paramref name="rootCompound"/> for <paramref name="ownerUid"/>, starts every task of the plan, and returns the
    ///         branches it took.
    /// </summary>
    private List<int>? PlanAndStart(string rootCompound, EntityUid ownerUid)
    {
        var plan = Plan(rootCompound, ownerUid, out var blackboard);
        foreach (var task in plan?.Tasks ?? [])
        {
            task.Operator.Startup(blackboard);
        }

        return plan?.BranchTraversalRecord;
    }

    private HTNPlan? Plan(string rootCompound, EntityUid ownerUid, out NPCBlackboard blackboard)
    {
        blackboard = new NPCBlackboard();
        blackboard.SetValue(NPCBlackboard.Owner, ownerUid);

        var job = new HTNPlanJob(10, Server.ProtoMan, new HTNCompoundTask { Task = rootCompound }, blackboard, null);
        for (var i = 0; i < 100 && job.Status != JobStatus.Finished; i++)
        {
            job.Run();
        }

        Assert.That(job.Exception, Is.Null);
        return job.Result;
    }

    private static float BreakOffDamage(IEntityManager entManager, EntityUid mobUid)
    {
        var settings = entManager.GetComponent<KsNpcFairnessComponent>(mobUid).Survive!;
        Assert.That(entManager.System<MobThresholdSystem>().TryGetThresholdForState(mobUid, MobState.Critical, out var critical));
        return settings.BreakOffFraction * (float) critical!.Value;
    }

    private static int Ticks(IGameTiming timing, TimeSpan time)
    {
        return (int) Math.Ceiling(time.TotalSeconds * timing.TickRate);
    }

    private void SetDamage(IEntityManager entManager, EntityUid mobUid, float damage)
    {
        var blunt = Server.ProtoMan.Index(BluntDamage);
        entManager.System<DamageableSystem>().SetDamage(mobUid, new DamageSpecifier(blunt, damage));
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUp()
    {
        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-2, -2), new Vector2i(4, 4)).Owner;
        });

        return (entManager, gridUid);
    }
}
