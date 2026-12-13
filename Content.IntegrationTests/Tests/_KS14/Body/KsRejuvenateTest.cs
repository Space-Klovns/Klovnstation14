#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Administration.Systems;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Body;

/// <summary>
///     Rejuvenating a body empties every solution its metabolizers read from, not just the blood, and leaves the
///         blood refilled.
/// </summary>
[TestFixture]
[TestOf(typeof(BodySystem))]
public sealed class KsRejuvenateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestRejuvenateReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private readonly ProtoId<ReagentPrototype> _reagent = "KsTestRejuvenateReagent";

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

    private Solution Blood(EntityUid body)
    {
        var bloodstream = SComp<BloodstreamComponent>(body);
        Assert.That(Server.System<SharedSolutionContainerSystem>().TryGetSolution(body, bloodstream.BloodSolutionName, out _, out var blood), Is.True);
        return blood!;
    }

    [Test]
    public async Task RejuvenateEmptiesEveryBodySolutionAndRefillsTheBlood()
    {
        var map = await Pair.CreateTestMap();
        var solutions = Server.System<SharedSolutionContainerSystem>();

        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity(HumanPrototype, map.GridCoords);
            var bloodstream = SComp<BloodstreamComponent>(human);
            var stomach = Stomach(human);
            Assert.That(Server.System<BodySystem>().TryGetOrgansWithComponent<LungComponent>(human, out var lungs), Is.True);
            var lung = lungs.First();

            var filled = new List<Entity<SolutionComponent>>
            {
                Solution(stomach, StomachSystem.DefaultSolutionName),
                Solution(stomach, StomachSystem.KsPillSolutionName),
                Solution(lung.Owner, lung.Comp.SolutionName),
                Solution(human, bloodstream.MetabolitesSolutionName),
            };
            foreach (var solution in filled)
            {
                Assert.That(solutions.TryAddReagent(solution, _reagent, 5), Is.True);
            }

            Assert.That(Server.System<SharedBloodstreamSystem>().TryBleedOut((human, bloodstream), FixedPoint2.New(100)), Is.True);
            var reference = bloodstream.BloodReferenceSolution.Volume;
            Assert.That(Blood(human).Volume, Is.LessThan(reference));

            Server.System<RejuvenateSystem>().PerformRejuvenate(human);

            foreach (var solution in filled)
            {
                Assert.That(solution.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.Zero),
                    $"Rejuvenating must empty the {solution.Comp.Id} solution.");
            }

            Assert.That(Blood(human).Volume, Is.EqualTo(reference), "Rejuvenating must leave the blood refilled.");
        });
    }
}
