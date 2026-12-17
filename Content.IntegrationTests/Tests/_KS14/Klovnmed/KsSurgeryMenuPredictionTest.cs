#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared.DoAfter;
using Content.Shared.Standing;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     Inserting what is held, picked from the surgery menu, starts at once on the picking client, and still goes
///         through on the server although the menu closes as it is picked.
/// </summary>
[TestOf(typeof(KsConstructionEdgeMenuSystem))]
public sealed class KsSurgeryMenuPredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string Patient = "MobHuman";
    private const string AttachLeftArm = "attach:ArmLeft";

    [Test]
    public async Task InsertingFromTheMenuIsPredicted()
    {
        await SpawnTarget(Patient);
        await Server.WaitPost(() =>
        {
            SEntMan.System<StandingStateSystem>().Down(STarget!.Value, playSound: false, dropHeldItems: false, force: true);
            SEntMan.System<BodyHierarchySystem>().TryGetOrgan(STarget.Value, "ArmLeft", out var arm);
            SEntMan.System<DismembermentSystem>().DismemberPart(STarget.Value, arm!.Value.Owner);
            SEntMan.DeleteEntity(arm.Value.Owner);
        });
        await RunTicks(2);
        var chainsaw = await PlaceInHands("Chainsaw");

        // Alt-click, which opens the menu on the server.
        await Server.WaitPost(() =>
        {
            var verbSystem = SEntMan.System<SharedVerbSystem>();
            var verb = verbSystem.GetLocalVerbs(STarget!.Value, SPlayer, typeof(AlternativeVerb)).OrderByDescending(v => v.Priority).First();
            verbSystem.ExecuteVerb(verb, SPlayer, STarget.Value);
        });
        await RunTicks(5);

        // Pick, as the radial does: the pick, then the menu closing.
        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<UserInterfaceSystem>().TryGetOpenUi(CTarget!.Value, KsConstructionEdgeMenuUiKey.Key, out var bui), Is.True,
                "the menu should be open on the client");
            bui!.SendPredictedMessage(new KsConstructionEdgeMenuSelectMessage(AttachLeftArm));
            bui.Close();
        });

        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<DoAfterComponent>(CPlayer).DoAfters.Values.Any(doAfter => !doAfter.Completed && !doAfter.Cancelled), Is.True,
                "the client should start inserting at once, before the server answers"));

        await RunTicks(5);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<BodyHierarchySystem>().TryGetOrgan(STarget!.Value, "ArmLeft", out var arm);
            Assert.That(arm?.Owner, Is.EqualTo(ToServer(chainsaw)), "the server should insert it too, menu closed or not");
        });
    }
}
