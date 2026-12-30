#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Anchorless.Components;
using Content.Shared._KS14.Anchorless.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Anchorless;

/// <summary>
///     The identities an Anchorless remembers: shared by communion, worn from the transform window, and kept
///         once their owners are gone. The horror form is taken and left again on top of them.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedAnchorlessIdentitySystem)), TestOf(typeof(AnchorlessHorrorSystem))]
public sealed class KsAnchorlessIdentityTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";

    private const string OwnName = "Ada One";
    private const string OtherName = "Bea Two";

    [Test]
    public async Task ALearnedIdentityIsWornAndOutlivesItsOwner()
    {
        var testMap = await Pair.CreateTestMap();
        var player = await SpawnAnchorless(OwnName, testMap.GridCoords);
        var other = await SpawnAnchorless(OtherName, testMap.GridCoords);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, player));
        await Pair.RunTicksSync(10);

        var antagComponent = SEntMan.GetComponent<KsAnchorlessAntagComponent>(player);
        await Server.WaitAssertion(() =>
        {
            SEntMan.EventBus.RaiseLocalEvent(player, new AnchorlessCommunionActionEvent { Performer = player, Target = other });
            Assert.That(Names(player), Is.EquivalentTo(new[] { OwnName, OtherName }), "communion should teach the one who started it");
            Assert.That(Names(other), Is.EquivalentTo(new[] { OwnName, OtherName }), "and the one it was done with");

            SEntMan.EventBus.RaiseLocalEvent(player, new AnchorlessTransformActionEvent { Performer = player });
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var clientPlayer = ToClientUid(player);
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(clientPlayer, AnchorlessTransformUiKey.Key, out var bui),
                "the transform action should open its window");
            var learned = CEntMan.GetComponent<KsAnchorlessAntagComponent>(clientPlayer).LearnedIdentities
                .Single(identity => identity.OriginalName == OtherName);
            bui!.SendMessage(new AnchorlessTransformIdentitySelectMessage(CEntMan.GetNetEntity(learned.StoredIdentity!.Value)));
        });
        await Pair.RunTicksSync(10);
        await AssertServerName(player, OtherName, "picking an identity should put it on");

        // The horror form, and back out of it once the identity's owner is gone.
        await Server.WaitPost(() => SEntMan.EventBus.RaiseLocalEvent(player, new AnchorlessHorrorActionEvent { Performer = player }));
        await Pair.RunTicksSync(10);
        await AssertHorror(player, true, "the action should take the horror form");
        Assert.That(antagComponent.HorrorArmbladeAction, Is.Not.Null, "the horror form comes with an armblade");

        await Server.WaitPost(() => SEntMan.DeleteEntity(other));
        await Server.WaitPost(() => SEntMan.EventBus.RaiseLocalEvent(player, new AnchorlessHorrorActionEvent { Performer = player }));
        await Pair.RunTicksSync(10);
        await AssertHorror(player, false, "the action should leave the horror form again");
        Assert.That(antagComponent.HorrorArmbladeAction, Is.Null, "the armblade goes with the horror form");
    }

    private async Task<EntityUid> SpawnAnchorless(string name, EntityCoordinates coordinates)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(Human, coordinates);
            SEntMan.System<MetaDataSystem>().SetEntityName(uid, name);
            SEntMan.EnsureComponent<KsAnchorlessAntagComponent>(uid);
        });
        return uid;
    }

    private string[] Names(EntityUid uid)
    {
        return SEntMan.GetComponent<KsAnchorlessAntagComponent>(uid).LearnedIdentities.Select(identity => identity.OriginalName).ToArray();
    }

    private async Task AssertServerName(EntityUid uid, string name, string message)
    {
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<MetaDataComponent>(uid).EntityName, Is.EqualTo(name), message));
    }

    /// <summary>
    ///     On both sides: the client predicts the action, so it has to know which form it is in.
    /// </summary>
    private async Task AssertHorror(EntityUid uid, bool horror, string message)
    {
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsAnchorlessAntagComponent>(uid).HorrorForm, Is.EqualTo(horror), message));
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<KsAnchorlessAntagComponent>(ToClientUid(uid)).HorrorForm, Is.EqualTo(horror),
            $"{message}, and the client should know"));
    }
}
