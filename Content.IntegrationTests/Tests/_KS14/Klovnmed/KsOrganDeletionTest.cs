#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Helpers;
using Content.Shared._KS14.Klovnmed;
using Content.Shared.Body;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     Deleting an organ in a living body takes it, and whatever was on it, out of the body once each.
/// </summary>
[TestFixture]
[TestOf(typeof(BodyHierarchySystem))]
public sealed class KsOrganDeletionTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly ProtoId<OrganCategoryPrototype> Arm = "ArmRight";
    private static readonly ProtoId<OrganCategoryPrototype> Hand = "HandRight";

    [Test]
    public async Task ADeletedOrganLeavesOnce()
    {
        var map = await Pair.CreateTestMap();
        EntityUid body = default, arm = default, hand = default;
        await Server.WaitAssertion(() =>
        {
            body = SEntMan.SpawnEntity(Human, map.GridCoords);
            SEntMan.EnsureComponent<TestListenerComponent>(body);
            var hierarchySystem = SEntMan.System<BodyHierarchySystem>();
            Assert.That(hierarchySystem.TryGetOrgan(body, Arm, out var armEntity), "precondition: has an arm");
            Assert.That(hierarchySystem.TryGetOrgan(body, Hand, out var handEntity), "precondition: has a hand");
            (arm, hand) = (armEntity!.Value.Owner, handEntity!.Value.Owner);

            SEntMan.DeleteEntity(arm);
            Assert.That(SEntMan.Deleted(hand), "precondition: the hand was on the arm");

            var removed = SEntMan.System<KsOrganRemovedListenerSystem>().GetEvents(body).Select(args => args.Organ).ToArray();
            Assert.That(removed, Is.EquivalentTo(new[] { arm, hand }));
            Assert.That(hierarchySystem.TryGetOrgan(body, Arm, out _), Is.False, "the arm is still counted");
        });
    }
}

public sealed partial class KsOrganRemovedListenerSystem : TestListenerSystem<OrganRemovedFromEvent>;
