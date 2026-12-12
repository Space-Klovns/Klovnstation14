#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Body;

/// <summary>
///     A reagent that stays in the blood isn't lost by bleeding, and hemorrhinol keeps its blood loss doubled while it
///         lasts.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedBloodstreamSystem))]
public sealed class KsStaysInBloodTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestStaysInBloodReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
  ksStaysInBlood: true

- type: reagent
  id: KsTestBledReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly ProtoId<ReagentPrototype> HemorrhinolReagent = "Hemorrhinol";
    private static readonly EntProtoId SevereHemorrhageStatusEffect = "KsStatusEffectHemorrhageSevere";
    private readonly ProtoId<ReagentPrototype> _staysInBloodReagent = "KsTestStaysInBloodReagent";
    private readonly ProtoId<ReagentPrototype> _bledReagent = "KsTestBledReagent";

    [Test]
    public async Task ReagentThatStaysInTheBloodIsNotBledOut()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(human, bloodstream.BloodSolutionName, out var blood, out var bloodSolution), Is.True);
            Assert.That(solutions.TryAddReagent(blood!.Value, _staysInBloodReagent, FixedPoint2.New(10)), Is.True);
            Assert.That(solutions.TryAddReagent(blood.Value, _bledReagent, FixedPoint2.New(10)), Is.True);
            var volumeBefore = bloodSolution!.Volume;

            Assert.That(Server.System<SharedBloodstreamSystem>().TryBleedOut((human, bloodstream), FixedPoint2.New(100)), Is.True);

            Assert.That(bloodSolution.Volume, Is.LessThan(volumeBefore), "Bleeding must still take blood.");
            Assert.That(bloodSolution.GetTotalPrototypeQuantity(_bledReagent), Is.LessThan(FixedPoint2.New(10)),
                "Bleeding takes other reagents with the blood.");
            Assert.That(bloodSolution.GetTotalPrototypeQuantity(_staysInBloodReagent), Is.EqualTo(FixedPoint2.New(10)),
                "Bleeding must not take a reagent that stays in the blood.");
        });
    }

    /// <summary>
    ///     Hemorrhinol, as set up in its prototype: it stays in the blood, and doubles blood loss while it is there.
    /// </summary>
    [Test]
    public async Task HemorrhinolStaysInTheBloodAndDoublesLoss()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;

        await Server.WaitAssertion(() =>
        {
            human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(human, bloodstream.BloodSolutionName, out var blood, out var bloodSolution), Is.True);
            Assert.That(solutions.TryAddReagent(blood!.Value, HemorrhinolReagent, FixedPoint2.New(10)), Is.True);

            Assert.That(Server.System<SharedBloodstreamSystem>().TryBleedOut((human, bloodstream), FixedPoint2.New(100)), Is.True);
            Assert.That(bloodSolution!.GetTotalPrototypeQuantity(HemorrhinolReagent), Is.EqualTo(FixedPoint2.New(10)),
                "Bleeding must not take hemorrhinol out of the blood.");
        });

        await Pair.RunTicksSync(2 * Server.ResolveDependency<IGameTiming>().TickRate);

        await Server.WaitAssertion(() =>
            Assert.That(Server.System<StatusEffectsSystem>().HasStatusEffect(human, SevereHemorrhageStatusEffect), Is.True,
                "Hemorrhinol in the blood must double blood loss."));
    }
}
