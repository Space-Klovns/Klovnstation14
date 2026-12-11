#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.ComplexShove;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ComplexShove;

/// <summary>
///     Shoves are predicted, so whether someone is shove immune has to be answered the same on the shover's client as on the
///         server: an energy shield that only protects while on must do so on a client that isn't the holder's.
/// </summary>
[TestOf(typeof(KsShoveImmuneSystem))]
public sealed class KsShoveImmunePredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static readonly EntProtoId EnergyShield = "EnergyShield";

    [Test]
    public async Task EnergyShieldImmunityFollowsItsToggleOnTheClient()
    {
        var shieldNetEntity = await PlaceInHands(EnergyShield);
        var shieldUid = SEntMan.GetEntity(shieldNetEntity);
        var playerUid = SEntMan.GetEntity(Player);
        var clientPlayerUid = CEntMan.GetEntity(Player);

        await RunTicks(5);
        // The shield starts on (the energy shield recharges as it is switched on): switch it off first.
        await Server.WaitPost(() => SEntMan.System<ItemToggleSystem>().TryDeactivate(shieldUid, playerUid));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(clientPlayerUid), Is.False,
                "A switched-off energy shield made its holder shove immune on a client."));

        await Server.WaitPost(() => Assert.That(SEntMan.System<ItemToggleSystem>().TryActivate(shieldUid, playerUid)));
        await RunTicks(5);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(playerUid), Is.True, "The server disagrees."));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(clientPlayerUid), Is.True,
                "A switched-on energy shield didn't make its holder shove immune on a client: shoves would mispredict."));
    }
}
