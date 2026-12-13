#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.ComplexShove;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ComplexShove;

/// <summary>
///     Shoves are predicted, so whether someone is shove immune has to be answered the same on the client as on the server: a
///         shield that only protects while on must do so on the holder's own client, which the toggle reaches over the network.
/// </summary>
[TestOf(typeof(KsShoveImmuneSystem))]
public sealed class KsShoveImmunePredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsShoveImmunePredictionToggledShield
  components:
  - type: ItemToggle
  - type: KsShoveImmune
    source: Held
    requiresActivated: true
";

    private readonly EntProtoId _toggledShield = "KsShoveImmunePredictionToggledShield";

    [Test]
    public async Task ToggledShieldImmunityFollowsItsToggleOnTheClient()
    {
        var shieldNetEntity = await PlaceInHands(_toggledShield);
        var shieldUid = SEntMan.GetEntity(shieldNetEntity);
        var playerUid = SEntMan.GetEntity(Player);
        var clientPlayerUid = CEntMan.GetEntity(Player);

        await RunTicks(5);
        // Switch it off first, whatever it starts as.
        await Server.WaitPost(() => SEntMan.System<ItemToggleSystem>().TryDeactivate(shieldUid, playerUid));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(clientPlayerUid), Is.False,
                "A switched-off shield made its holder shove immune on a client."));

        await Server.WaitPost(() => Assert.That(SEntMan.System<ItemToggleSystem>().TryActivate(shieldUid, playerUid)));
        await RunTicks(5);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(playerUid), Is.True, "The server disagrees."));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(clientPlayerUid), Is.True,
                "A switched-on shield didn't make its holder shove immune on a client: shoves would mispredict."));
    }
}
