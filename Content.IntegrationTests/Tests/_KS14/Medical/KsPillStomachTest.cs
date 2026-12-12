#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Medical;
using Content.Shared.Administration.Systems;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Medical;
using Content.Shared.Metabolism;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Medical;

/// <summary>
///     Swallowed pills sit in their own stomach solution and reach the blood without the digestion loss food and drink
///         have. The health analyzer lists what is in the blood and the stomach.
/// </summary>
[TestFixture]
[TestOf(typeof(StomachSystem))]
public sealed class KsPillStomachTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestPillReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing

- type: reagent
  id: KsTestFoodReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId PillPrototype = "Pill";
    private static readonly ProtoId<MetabolismStagePrototype> DigestionStage = "Digestion";
    private static readonly ProtoId<MetabolismStagePrototype> PillDigestionStage = "KsPillDigestion";
    private readonly ProtoId<ReagentPrototype> PillReagent = "KsTestPillReagent";
    private readonly ProtoId<ReagentPrototype> FoodReagent = "KsTestFoodReagent";

    private Entity<StomachComponent> Stomach(EntityUid body)
    {
        Assert.That(Server.System<BodySystem>().TryGetOrgansWithComponent<StomachComponent>(body, out var stomachs), Is.True);
        return stomachs.Single();
    }

    private Entity<SolutionComponent> Solution(EntityUid owner, string name)
    {
        Assert.That(Server.System<SharedSolutionContainerSystem>().TryGetSolution(owner, name, out var solution, out _), Is.True,
            $"{SEntMan.ToPrettyString(owner)} has no {name} solution.");
        return solution!.Value;
    }

    /// <summary>
    ///     Has <paramref name="human"/> swallow a pill holding <paramref name="amount"/> of <paramref name="reagent"/>,
    ///         however long that takes.
    /// </summary>
    /// <param name="beforeSwallowing">Runs just before the swallow, to set the stomach up.</param>
    private async Task SwallowPill(EntityUid human, ProtoId<ReagentPrototype> reagent, FixedPoint2 amount, Action? beforeSwallowing = null)
    {
        var solutions = Server.System<SharedSolutionContainerSystem>();
        EntityUid pill = default;

        await Server.WaitAssertion(() =>
        {
            pill = SEntMan.SpawnEntity(PillPrototype, SEntMan.GetComponent<TransformComponent>(human).Coordinates);
            Assert.That(solutions.TryGetSolution(pill, SComp<EdibleComponent>(pill).Solution, out var pillSolution, out _), Is.True);
            Assert.That(solutions.TryAddReagent(pillSolution!.Value, reagent, amount), Is.True);

            beforeSwallowing?.Invoke();

            Assert.That(Server.System<IngestionSystem>().TryIngest(human, pill), Is.True);
        });

        for (var i = 0; i < 600 && SEntMan.EntityExists(pill); i++)
        {
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(pill), Is.False, "The pill was never swallowed."));
    }

    private Solution Blood(EntityUid body)
    {
        var bloodstream = SComp<BloodstreamComponent>(body);
        Assert.That(Server.System<SharedSolutionContainerSystem>().TryGetSolution(body, bloodstream.BloodSolutionName, out _, out var blood), Is.True);
        return blood!;
    }

    [Test]
    public async Task PillReagentsReachTheBloodWhole()
    {
        var map = await Pair.CreateTestMap();
        var solutions = Server.System<SharedSolutionContainerSystem>();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var stomach = Stomach(human);
            var food = Solution(stomach, StomachSystem.DefaultSolutionName);
            var pills = Solution(stomach, StomachSystem.KsPillSolutionName);
            solutions.RemoveAllSolution(food);
            solutions.RemoveAllSolution(pills);

            Assert.That(solutions.TryAddReagent(pills, PillReagent, 10), Is.True);
            Assert.That(solutions.TryAddReagent(food, FoodReagent, 10), Is.True);

            // One metabolism pass of the stomach alone, with no tick for the blood to move anything on.
            Server.System<MetabolizerSystem>().TryMetabolize(
                new Entity<MetabolizerComponent, OrganComponent?, SolutionManagerComponent?>(stomach.Owner, SComp<MetabolizerComponent>(stomach.Owner), null, null));

            var blood = Blood(human);
            var pillRemoved = FixedPoint2.New(10) - pills.Comp.Solution.GetTotalPrototypeQuantity(PillReagent);
            var foodRemoved = FixedPoint2.New(10) - food.Comp.Solution.GetTotalPrototypeQuantity(FoodReagent);

            Assert.That(pillRemoved, Is.GreaterThan(FixedPoint2.Zero), "The pill stomach must absorb into the blood.");
            Assert.That(foodRemoved, Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(blood.GetTotalPrototypeQuantity(PillReagent), Is.EqualTo(pillRemoved),
                "Everything absorbed from a pill must reach the blood.");
            Assert.That(blood.GetTotalPrototypeQuantity(FoodReagent), Is.LessThan(foodRemoved),
                "Food and drink still lose part of what they absorb.");
        });
    }

    [Test]
    public async Task SwallowedPillGoesToThePillStomach()
    {
        var map = await Pair.CreateTestMap();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        EntityUid human = default;

        await Server.WaitPost(() => human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords));

        await SwallowPill(human, PillReagent, 10, () =>
        {
            var stomach = Stomach(human);
            solutions.RemoveAllSolution(Solution(stomach, StomachSystem.DefaultSolutionName));
            solutions.RemoveAllSolution(Solution(stomach, StomachSystem.KsPillSolutionName));
        });

        await Server.WaitAssertion(() =>
        {
            var stomach = Stomach(human);
            var food = Solution(stomach, StomachSystem.DefaultSolutionName).Comp.Solution;
            var pills = Solution(stomach, StomachSystem.KsPillSolutionName).Comp.Solution;
            Assert.That(food.GetTotalPrototypeQuantity(PillReagent), Is.EqualTo(FixedPoint2.Zero),
                "A pill must not go into the food stomach.");
            Assert.That(pills.GetTotalPrototypeQuantity(PillReagent), Is.GreaterThan(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task VomitingEmptiesThePillStomach()
    {
        var map = await Pair.CreateTestMap();
        var solutions = Server.System<SharedSolutionContainerSystem>();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var pills = Solution(Stomach(human), StomachSystem.KsPillSolutionName);
            Assert.That(solutions.TryAddReagent(pills, PillReagent, 10), Is.True);

            Server.System<VomitSystem>().Vomit(human, force: true);

            Assert.That(pills.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task EveryDigestingStomachAbsorbsPills()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract
                    || !prototype.Components.ContainsKey(factory.GetComponentName<StomachComponent>())
                    || !prototype.TryGetComponent<MetabolizerComponent>(out var metabolizer, factory))
                    continue;

                List<ProtoId<MetabolismStagePrototype>> stages = metabolizer.Stages;
                if (!stages.Contains(DigestionStage))
                    continue;

                Assert.That(stages, Does.Contain(PillDigestionStage),
                    $"{prototype.ID} digests food but would never absorb swallowed pills.");
                Assert.That(stages.IndexOf(PillDigestionStage), Is.EqualTo(stages.IndexOf(DigestionStage) + 1),
                    $"{prototype.ID} must absorb pills right after digestion.");
            }
        });
    }

    [Test]
    public async Task HealthAnalyzerListsBloodAndStomachChemicals()
    {
        var map = await Pair.CreateTestMap();
        var solutions = Server.System<SharedSolutionContainerSystem>();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            Assert.That(solutions.TryGetSolution(human, bloodstream.BloodSolutionName, out var blood, out _), Is.True);
            Assert.That(solutions.TryAddReagent(blood!.Value, PillReagent, 5), Is.True);

            var stomach = Stomach(human);
            Assert.That(solutions.TryAddReagent(Solution(stomach, StomachSystem.DefaultSolutionName), FoodReagent, 3), Is.True);
            Assert.That(solutions.TryAddReagent(Solution(stomach, StomachSystem.KsPillSolutionName), FoodReagent, 2), Is.True);

            var state = Server.System<HealthAnalyzerSystem>().GetHealthAnalyzerUiState(human);

            Assert.That(state.KsBloodReagents, Is.Not.Null);
            Assert.That(state.KsBloodReagents!.Single(r => r.Reagent.Prototype == PillReagent).Quantity, Is.EqualTo(FixedPoint2.New(5)));
            foreach (var (bloodReagent, _) in bloodstream.BloodReferenceSolution)
            {
                Assert.That(state.KsBloodReagents.Any(r => r.Reagent == bloodReagent), Is.False,
                    "Blood itself is not a chemical to list.");
            }

            Assert.That(state.KsStomachReagents, Is.Not.Null);
            Assert.That(state.KsStomachReagents!.Single(r => r.Reagent.Prototype == FoodReagent).Quantity, Is.EqualTo(FixedPoint2.New(5)),
                "The food and pill solutions are listed together as the stomach.");
        });
    }

    [Test]
    public async Task PillIntoAStomachWithoutAPillSolutionKeepsItsReagents()
    {
        var map = await Pair.CreateTestMap();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        EntityUid human = default;

        await Server.WaitPost(() => human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords));

        await SwallowPill(human, PillReagent, 10, () =>
        {
            // A stomach initialised before the pill solution existed, as one loaded from a save would be.
            var stomach = Stomach(human);
            solutions.RemoveAllSolution(Solution(stomach, StomachSystem.DefaultSolutionName));
            SEntMan.DeleteEntity(Solution(stomach, StomachSystem.KsPillSolutionName).Owner);
            Assert.That(solutions.TryGetSolution(stomach.Owner, StomachSystem.KsPillSolutionName, out _, out _), Is.False);
        });

        await Server.WaitAssertion(() =>
        {
            var food = Solution(Stomach(human), StomachSystem.DefaultSolutionName).Comp.Solution;
            var inBlood = Blood(human).GetTotalPrototypeQuantity(PillReagent);
            Assert.That(food.GetTotalPrototypeQuantity(PillReagent) + inBlood, Is.GreaterThan(FixedPoint2.Zero),
                "A pill swallowed by a stomach without a pill solution must go into its main one, not vanish.");
        });
    }
}
