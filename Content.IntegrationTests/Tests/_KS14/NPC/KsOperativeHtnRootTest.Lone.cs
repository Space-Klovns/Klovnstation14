#nullable enable
using System.Linq;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Ranged;
using Content.Shared._KS14.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The lone survivor (<see cref="KsNpcLoneSurvivorSystem"/>) through the operative root and the raid scavengers' root: alone
///         (an ally went down beside it), nothing in sight, it retreats and holds; alone, it never pushes up, and does not
///         close in until its lone hold is over. Always on its own, with an ally near, or without the settings (the Field
///         Commander's operatives), everything is as before.
/// </summary>
public sealed partial class KsOperativeHtnRootTest
{
    private readonly EntProtoId _loneSettings = "KsOperativeRootTestLone";

    // The module's.
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    [TestPrototypes]
    private const string LonePrototypes = @"
# A survivor once an ally within 10 tiles goes down and leaves nobody there: added to a stand-in, and to its allies.
- type: entity
  id: KsOperativeRootTestLone
  categories: [ HideSpawnMenu ]
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      aloneRange: 10
      loneMinHoldTime: 15
      loneMaxHoldTime: 15
      loneRearmTime: 20
";

    public enum LoneCase
    {
        /// <summary>With the settings, and its one ally near went down: alone.</summary>
        Alone,
        /// <summary>With the settings and nobody near, ever: not alone.</summary>
        AlwaysSolo,
        /// <summary>With the settings, an ally near went down and another with them is still near: not alone.</summary>
        Ally,
        /// <summary>Nobody near, without the settings, as the Field Commander's: never alone.</summary>
        NoSettings,
    }

    /// <summary>
    ///     Adds the lone settings to the mob unless <paramref name="loneCase"/> is <see cref="LoneCase.NoSettings"/>; for
    ///         <see cref="LoneCase.Alone"/> and <see cref="LoneCase.Ally"/> an ally with them, inside the room, that goes down,
    ///         and for <see cref="LoneCase.Ally"/> another that stays.
    /// </summary>
    private void StageLone(IEntityManager entManager, EntityUid mobUid, EntityUid gridUid, LoneCase loneCase)
    {
        var settingsPrototype = Pair.Server.ProtoMan.Index(_loneSettings);

        if (loneCase != LoneCase.NoSettings)
            entManager.AddComponents(mobUid, settingsPrototype);

        if (loneCase == LoneCase.Ally)
            entManager.AddComponents(SpawnAt(entManager, SyndicateMob, gridUid, 5, 1), settingsPrototype);

        if (loneCase is LoneCase.Alone or LoneCase.Ally)
        {
            var downedUid = SpawnAt(entManager, SyndicateMob, gridUid, 4, 1);
            entManager.AddComponents(downedUid, settingsPrototype);
            entManager.System<Content.Shared.Mobs.Systems.MobStateSystem>().ChangeMobState(downedUid, Content.Shared.Mobs.MobState.Dead);
        }

        Assert.That(entManager.System<KsNpcLoneSurvivorSystem>().IsAloneInFight(mobUid), Is.EqualTo(loneCase == LoneCase.Alone),
            "the staging should make it alone only in the alone case");
    }

    /// <summary>
    ///     A lone hold just over, so that a lone retreat is not due again until its re-arm is up: a no-op for a mob not alone.
    /// </summary>
    private static void StageLoneRearming(IEntityManager entManager, EntityUid mobUid)
    {
        entManager.System<KsNpcLoneSurvivorSystem>().StartLoneHold(mobUid);
        entManager.RemoveComponent<Content.Server._KS14.NPC.Recovery.NpcRecoveringComponent>(mobUid);
    }

    /// <summary>
    ///     In a fight with nothing in sight, alone: it retreats and starts holding a corner. Always on its own, with an ally
    ///         near, or without the settings, it does not.
    /// </summary>
    [TestCase(LoneCase.Alone)]
    [TestCase(LoneCase.AlwaysSolo)]
    [TestCase(LoneCase.Ally)]
    [TestCase(LoneCase.NoSettings)]
    public async Task TestLoneSurvivorRetreatsAndHolds(LoneCase loneCase)
    {
        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, knownThreat: true, mobPrototype: HandsMob,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                StageLone(entManager, mobUid, gridUid, loneCase);
            });

        var holds = plan.Tasks.Any(task => task.Operator is StartLoneHoldOperator);
        Assert.That(holds, Is.EqualTo(loneCase == LoneCase.Alone), $"lone hold: got {Describe(plan)}");
    }

    /// <summary>
    ///     Called to a squadmate's fight round the corner with its peek just taken, it pushes up (as in
    ///         <see cref="TestPinnedDownPeeksLessAndNeverPushes"/>), unless it is alone: then it never pushes. Re-arming after a
    ///         lone hold, so that the lone retreat above does not hide whether the push itself is gated.
    /// </summary>
    [TestCase(LoneCase.Alone)]
    [TestCase(LoneCase.AlwaysSolo)]
    [TestCase(LoneCase.Ally)]
    [TestCase(LoneCase.NoSettings)]
    public async Task TestNobodyPushesAlone(LoneCase loneCase)
    {
        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                StageCalledOutRoundTheCorner(entManager, mobUid, gridUid);
                StageLone(entManager, mobUid, gridUid, loneCase);
                StageLoneRearming(entManager, mobUid);

                var now = Robust.Shared.IoC.IoCManager.Resolve<IGameTiming>().CurTime;
                var blackboard = entManager.GetComponent<HTNComponent>(mobUid).Blackboard;
                blackboard.SetValue("PeekDueAt", now + System.TimeSpan.FromSeconds(5));
            });

        var pushes = plan.Tasks.Any(task => task.Operator is MoveToOperator { TargetKey: "SupportTargetCoordinates" });
        Assert.That(pushes, Is.EqualTo(loneCase != LoneCase.Alone), $"push: got {Describe(plan)}");
    }

    /// <summary>
    ///     A hostile in sight and no new firing spot due: it shoots, and closes in, unless it is alone with a lone retreat
    ///         armed, when it shoots from where it stands.
    /// </summary>
    [TestCase(LoneCase.Alone)]
    [TestCase(LoneCase.AlwaysSolo)]
    [TestCase(LoneCase.Ally)]
    [TestCase(LoneCase.NoSettings)]
    public async Task TestNobodyClosesInAlone(LoneCase loneCase)
    {
        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                StageVisibleHostile(entManager, mobUid, gridUid);
                StageLone(entManager, mobUid, gridUid, loneCase);

                // Its firing spot is not due: the nearest cover with a shot, not closing in, which comes next.
                var now = Robust.Shared.IoC.IoCManager.Resolve<IGameTiming>().CurTime;
                entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("RepositionDueAt", now + System.TimeSpan.FromSeconds(5));
            });

        Assert.Multiple(() =>
        {
            Assert.That(plan.Tasks.Any(task => task.Operator is GunOperator), $"it should shoot, got: {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is MoveToOperator { TargetKey: "TargetCoordinates" }),
                Is.EqualTo(loneCase != LoneCase.Alone),
                $"close in: got {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is JukeOperator), $"it should still back off: got {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is MoveToOperator { TargetKey: "OwnerCoordinates" }),
                Is.EqualTo(loneCase == LoneCase.Alone), $"steer on the spot, for the juke: got {Describe(plan)}");
        });
    }

    /// <summary>
    ///     The raid scavengers' root, a hostile lost a while ago and nothing in sight: alone, it holds a corner rather than walk
    ///         to where the hostile was; always on its own, with an ally near, or without the settings, it walks there as before.
    /// </summary>
    [TestCase(LoneCase.Alone)]
    [TestCase(LoneCase.AlwaysSolo)]
    [TestCase(LoneCase.Ally)]
    [TestCase(LoneCase.NoSettings)]
    public async Task TestLoneScavengerHoldsRatherThanSearch(LoneCase loneCase)
    {
        if (!Pair.Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob, root: _scavengerRoot,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                // Lost past the scavengers' hold right after losing sight, within their memory.
                StageContact(entManager, mobUid, gridUid, NpcContactState.Lost, age: System.TimeSpan.FromSeconds(5));
                StageLone(entManager, mobUid, gridUid, loneCase);
            });

        var holds = plan.Tasks.Any(task => task.Operator is StartLoneHoldOperator);
        var searches = plan.Tasks.Any(task => task.Operator is MoveToOperator { TargetKey: "ScavSearchCoordinates" });

        Assert.Multiple(() =>
        {
            Assert.That(holds, Is.EqualTo(loneCase == LoneCase.Alone), $"lone hold: got {Describe(plan)}");
            Assert.That(searches, Is.EqualTo(loneCase != LoneCase.Alone), $"search: got {Describe(plan)}");
        });
    }

    /// <summary>
    ///     The raid scavengers' root, a hostile in sight: it shoots, and walks up to it, unless it is alone, when it shoots from
    ///         where it stands (the walk is an optional step behind <c>LoneCloseInBarredPrecondition</c>).
    /// </summary>
    [TestCase(LoneCase.Alone)]
    [TestCase(LoneCase.AlwaysSolo)]
    [TestCase(LoneCase.Ally)]
    [TestCase(LoneCase.NoSettings)]
    public async Task TestLoneScavengerDoesNotCloseIn(LoneCase loneCase)
    {
        if (!Pair.Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob, root: _scavengerRoot,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                StageVisibleHostile(entManager, mobUid, gridUid);
                StageLone(entManager, mobUid, gridUid, loneCase);
            });

        Assert.Multiple(() =>
        {
            Assert.That(plan.Tasks.Any(task => task.Operator is GunOperator), $"it should shoot, got: {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is MoveToOperator { TargetKey: "TargetCoordinates" }),
                Is.EqualTo(loneCase != LoneCase.Alone), $"close in: got {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is MoveToOperator { TargetKey: "OwnerCoordinates" }),
                Is.EqualTo(loneCase == LoneCase.Alone), $"steer on the spot, for the juke: got {Describe(plan)}");
        });
    }

    /// <summary>
    ///     Alone, between the end of its lone hold and the re-arm: a hostile in sight, it closes in for a shot again (the
    ///         operative's gun compound and the scavenger's walk-up), and a hostile lost, a scavenger searches, so that it never
    ///         stands for good with no shot.
    /// </summary>
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task TestLoneSurvivorClosesInAgainAfterItsHold(bool lost, bool scavenger)
    {
        if (scavenger && !Pair.Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");

        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob,
            root: scavenger ? _scavengerRoot : (ProtoId<HTNCompoundPrototype>?) null,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);

                if (lost)
                    StageContact(entManager, mobUid, gridUid, NpcContactState.Lost, age: System.TimeSpan.FromSeconds(5));
                else
                    StageVisibleHostile(entManager, mobUid, gridUid);

                StageLone(entManager, mobUid, gridUid, LoneCase.Alone);
                StageLoneRearming(entManager, mobUid);

                var now = Robust.Shared.IoC.IoCManager.Resolve<IGameTiming>().CurTime;
                entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("RepositionDueAt", now + System.TimeSpan.FromSeconds(5));
            });

        var moveKey = lost ? "ScavSearchCoordinates" : "TargetCoordinates";
        Assert.That(plan.Tasks.Any(task => task.Operator is MoveToOperator move && move.TargetKey == moveKey),
            $"it should move ({moveKey}): got {Describe(plan)}");
    }
}
