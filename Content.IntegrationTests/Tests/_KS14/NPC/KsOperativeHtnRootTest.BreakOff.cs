#nullable enable
using System.Linq;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Fairness;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Ranged;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Breaking off hurt (<see cref="KsNpcSurviveSystem"/>) through the operative root: the last branch of the healing compound,
///         for an operative with nothing to heal with. Meds come first, and one without the settings fights on.
/// </summary>
public sealed partial class KsOperativeHtnRootTest
{
    private readonly EntProtoId _surviveSettings = "KsOperativeRootTestSurvive";

    [TestPrototypes]
    private const string BreakOffPrototypes = @"
# Breaking off at half of critical: added to a stand-in.
- type: entity
  id: KsOperativeRootTestSurvive
  categories: [ HideSpawnMenu ]
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    survive:
      breakOffFraction: 0.5
";

    public enum BreakOffCase
    {
        /// <summary>Hurt past its fraction with nothing to heal with: it breaks off.</summary>
        NoMeds,
        /// <summary>The same, with meds and over its heal threshold: it uses them instead.</summary>
        Meds,
        /// <summary>The same as <see cref="NoMeds"/> without the settings: it fights on.</summary>
        NoSettings,
    }

    /// <summary>
    ///     An armed operative in a fight, hurt past its break-off fraction: with nothing to heal with it falls back and starts
    ///         its hold; with meds it uses those; without the settings, as the Field Commander's, it goes on shooting.
    /// </summary>
    [TestCase(BreakOffCase.NoMeds)]
    [TestCase(BreakOffCase.Meds)]
    [TestCase(BreakOffCase.NoSettings)]
    public async Task TestHurtWithoutMedsBreaksOff(BreakOffCase breakOffCase)
    {
        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: CarryingMob,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                StageVisibleHostile(entManager, mobUid, gridUid);

                var settingsPrototype = Pair.Server.ProtoMan.Index(_surviveSettings);
                var fraction = settingsPrototype.TryComp<KsNpcFairnessComponent>(out var fairnessComponent,
                    entManager.ComponentFactory)
                    ? fairnessComponent.Survive!.BreakOffFraction
                    : throw new AssertionException("the settings prototype should have survive");

                if (breakOffCase != BreakOffCase.NoSettings)
                    entManager.AddComponents(mobUid, settingsPrototype);

                Assert.That(entManager.System<MobThresholdSystem>().TryGetThresholdForState(mobUid, MobState.Critical, out var critical));
                var damage = fraction * (float) critical!.Value + 1f;
                var blunt = new Content.Shared.Damage.DamageSpecifier(Pair.Server.ProtoMan.Index(BluntDamage), damage);
                entManager.System<Content.Shared.Damage.Systems.DamageableSystem>().SetDamage(mobUid, blunt);

                if (breakOffCase == BreakOffCase.Meds)
                {
                    entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("HealDamageThreshold", damage - 10f);
                    StageCarried(entManager, mobUid, TestMedipen);
                    entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>()
                        .AddHand(mobUid, "left", Content.Shared.Hands.Components.HandLocation.Left);
                }
            });

        var breaksOff = plan.Tasks.Any(task => task.Operator is StartBreakOffOperator);

        switch (breakOffCase)
        {
            case BreakOffCase.NoMeds:
                Assert.That(breaksOff, $"with nothing to heal with it should break off, got: {Describe(plan)}");
                break;
            case BreakOffCase.Meds:
                Assert.That(breaksOff, Is.False, $"with meds it should use those, got: {Describe(plan)}");
                Assert.That(plan.Tasks.Any(task => task.Operator.GetType().Name == "InteractUsingOperator"),
                    $"using them on itself, got: {Describe(plan)}");
                break;
            case BreakOffCase.NoSettings:
                Assert.That(breaksOff, Is.False, $"without survive it should never break off, got: {Describe(plan)}");
                Assert.That(plan.Tasks.Any(task => task.Operator is GunOperator), $"it should fight on, got: {Describe(plan)}");
                break;
        }
    }
}
