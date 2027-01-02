#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Klovnmed.OrganAttachmentOperation;
using Content.Shared.Body;
using Content.Shared.Standing;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     Attaching a part takes time, and goes on only as long as the part still fits.
/// </summary>
[TestOf(typeof(OrganAttachmentOperationSystem))]
public sealed class KsOrganAttachmentTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly ProtoId<OrganCategoryPrototype> Hand = "HandRight";
    private static readonly ProtoId<OrganCategoryPrototype> Arm = "ArmRight"; // what the hand goes onto

    [Test]
    public async Task OnlyOneOfTwoAttachingTheSamePartSucceeds()
    {
        var patient = await SpawnPatientWithoutHand();
        var hands = new[] { await TakeHandOffDonor(), await TakeHandOffDonor() };

        await Server.WaitAssertion(() =>
        {
            var otherSurgeon = SEntMan.SpawnEntity(Human, SEntMan.GetCoordinates(PlayerCoords));
            StartAttach(patient, SPlayer, hands[0]);
            StartAttach(patient, otherSurgeon, hands[1]);
        });
        await RunSeconds((float)OrganAttachmentOperationSystem.ReattachmentDuration.TotalSeconds + 1f);

        await Server.WaitAssertion(() =>
            Assert.That(hands.Count(hand => IsIn(hand, patient)), Is.EqualTo(1), "one hand, and only one, should have gone in"));
    }

    /// <param name="loseArm">Whether the arm the hand goes onto comes off meanwhile, rather than the patient getting up.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task StopsWhenItNoLongerFits(bool loseArm)
    {
        var patient = await SpawnPatientWithoutHand();
        var hand = await TakeHandOffDonor();

        await Server.WaitAssertion(() => StartAttach(patient, SPlayer, hand));
        await RunSeconds((float)OrganAttachmentOperationSystem.ReattachmentDuration.TotalSeconds / 2f);

        var arm = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            Assert.That(ActiveDoAfters.Any(), "precondition: still being attached");
            arm = Organ(patient, Arm);
            if (loseArm)
                SEntMan.System<DismembermentSystem>().DismemberPart(patient, arm);
            else
                SEntMan.System<StandingStateSystem>().Stand(patient, force: true);
        });
        await RunSeconds((float)OrganAttachmentOperationSystem.ReattachmentDuration.TotalSeconds);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsIn(hand, patient), Is.False, "the hand should not have gone into the patient");
            Assert.That(SEntMan.GetComponent<TransformComponent>(hand).ParentUid, Is.Not.EqualTo(arm), "nor into the arm");
        });
    }

    private void StartAttach(EntityUid patient, EntityUid user, EntityUid hand)
    {
        var target = new Entity<OrganAttachmentOperationComponent>(patient, SEntMan.GetComponent<OrganAttachmentOperationComponent>(patient));
        Assert.That(SEntMan.System<OrganAttachmentOperationSystem>().TryStartAttach(target, user, hand, Hand, isOrgan: true),
            "precondition: the hand fits at first");
    }

    private bool IsIn(EntityUid organ, EntityUid body)
    {
        return SEntMan.GetComponent<OrganComponent>(organ).HierarchyUid == body;
    }

    private EntityUid Organ(EntityUid body, ProtoId<OrganCategoryPrototype> category)
    {
        Assert.That(SEntMan.System<BodyHierarchySystem>().TryGetOrgan(body, category, out var organ), $"precondition: has {category}");
        return organ!.Value.Owner;
    }

    private async Task<EntityUid> SpawnPatientWithoutHand()
    {
        var patient = ToServer(await SpawnTarget(Human));
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<StandingStateSystem>().Down(patient, playSound: false, dropHeldItems: false, force: true);
            var hand = Organ(patient, Hand);
            SEntMan.System<DismembermentSystem>().DismemberPart(patient, hand);
            SEntMan.DeleteEntity(hand);
        });
        await RunTicks(2);
        return patient;
    }

    private async Task<EntityUid> TakeHandOffDonor()
    {
        var hand = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var donor = SEntMan.SpawnEntity(Human, SEntMan.GetCoordinates(PlayerCoords));
            hand = Organ(donor, Hand);
            SEntMan.System<DismembermentSystem>().DismemberPart(donor, hand);
            SEntMan.DeleteEntity(donor);
        });
        await RunTicks(2);
        return hand;
    }
}
