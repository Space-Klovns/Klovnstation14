#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Chemistry.Separation;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     As <see cref="KsInseparableGroupTests"/>, for an injector picking by its reagent whitelist.
/// </summary>
[TestOf(typeof(KsReagentSeparationSystem))]
public sealed class KsInseparableGroupInjectorTests : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksReagentSeparationGroup
  id: KsTestInjectorGroup
  name: reagent-name-water

- type: reagent
  id: KsTestInjectorHeavy
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-oily
  ksInseparableGroup: KsTestInjectorGroup

- type: reagent
  id: KsTestInjectorLight
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-oily
  ksInseparableGroup: KsTestInjectorGroup

- type: reagent
  id: KsTestInjectorLoner
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent

- type: injectorMode
  parent: BaseDrawMode
  id: KsTestGroupDrawMode

- type: entity
  id: KsTestGroupInjector
  components:
  - type: Solution
    id: injector
    solution:
      maxVol: 100
  - type: Injector
    activeModeProtoId: KsTestGroupDrawMode
    allowedModes:
    - KsTestGroupDrawMode
    currentTransferAmount: 20
    needHand: false
    breakOnHandChange: false
    reagentWhitelist:
    - KsTestInjectorLight

- type: entity
  id: KsTestGroupInjectorUser
  components:
  - type: DoAfter
";

    private static readonly EntProtoId BeakerPrototype = "Beaker";

    // Instance fields: these ids exist only in the test prototypes above.
    private readonly ProtoId<ReagentPrototype> _heavyReagent = "KsTestInjectorHeavy";
    private readonly ProtoId<ReagentPrototype> _lightReagent = "KsTestInjectorLight";
    private readonly ProtoId<ReagentPrototype> _lonerReagent = "KsTestInjectorLoner";
    private readonly EntProtoId _injectorPrototype = "KsTestGroupInjector";
    private readonly EntProtoId _injectorUserPrototype = "KsTestGroupInjectorUser";

    /// <summary>
    ///     15u heavy, 5u light (a 3:1 group) and 10u of an ordinary reagent.
    /// </summary>
    private Solution MakeMixture()
    {
        var solution = new Solution();
        solution.AddReagent(_heavyReagent, FixedPoint2.New(15));
        solution.AddReagent(_lightReagent, FixedPoint2.New(5));
        solution.AddReagent(_lonerReagent, FixedPoint2.New(10));
        return solution;
    }

    private static float Quantity(Solution solution, ProtoId<ReagentPrototype> reagent)
    {
        return (float)solution.GetTotalPrototypeQuantity(reagent);
    }

    /// <summary>
    ///     An injector that may draw only one member of a group draws the whole group, in proportion, and nothing else.
    /// </summary>
    [Test]
    public async Task AWhitelistedInjectorDrawsTheWholeGroup()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var solutionSystem = server.System<SharedSolutionContainerSystem>();
        EntityUid injectorUid = default;
        EntityUid beakerUid = default;
        EntityUid userUid = default;

        await server.WaitPost(() =>
        {
            injectorUid = server.EntMan.SpawnEntity(_injectorPrototype, testMap.GridCoords);
            beakerUid = server.EntMan.SpawnEntity(BeakerPrototype, testMap.GridCoords);
            userUid = server.EntMan.SpawnEntity(_injectorUserPrototype, testMap.GridCoords);
        });
        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            Assert.That(solutionSystem.TryGetSolution(beakerUid, "beaker", out var beakerEntity, out var beaker));
            Assert.That(solutionSystem.TryAddSolution(beakerEntity!.Value, MakeMixture()));

            var interactEvent = new AfterInteractEvent(userUid, injectorUid, beakerUid, testMap.GridCoords, canReach: true);
            server.EntMan.EventBus.RaiseLocalEvent(injectorUid, interactEvent);

            Assert.That(solutionSystem.TryGetSolution(injectorUid, "injector", out _, out var drawn));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Quantity(drawn!, _lightReagent), Is.GreaterThan(0f), "The injector drew nothing, so this proves nothing.");
                Assert.That(Quantity(drawn!, _heavyReagent), Is.EqualTo(3f * Quantity(drawn!, _lightReagent)).Within(0.05f),
                    "A whitelisted injector drew one member out of its group: InjectorSystem.cs TryDraw lost ExpandToGroups.");
                Assert.That(Quantity(drawn!, _lonerReagent), Is.Zero, "The injector drew what its whitelist leaves out.");
                Assert.That((float)(drawn!.Volume + beaker!.Volume), Is.EqualTo(30f).Within(0.02f), "The injector made or destroyed reagents.");
            }
        });
    }
}
