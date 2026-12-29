using Content.Client.Power;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Sensors;
using Content.Shared.Power;
using Robust.Client.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

/// <summary>
///     Regression coverage for the datalink machines' player-facing knobs.
///         The transmitter and receiver are deliberately non-networked (see
///         <see cref="KsDatalinkTransmitterComponent"/>), so their BUI handlers
///         must never <c>Dirty</c> the component: that trips the "dirtied a
///         non-networked component" debug assert the instant a player toggles or
///         tunes the machine. Every BUI message is driven through the real
///         client-&gt;server path, so a reintroduced <c>Dirty</c> call crashes here
///         exactly as it would in game.
/// </summary>
public sealed class KsDatalinkInteractionTest : InteractionTest
{
    private const string Transmitter = "KsMachineDatalinkTransmitter";
    private const string Receiver = "KsMachineDatalinkReceiver";
    private const string PublicBeacon = "KsMachineDatalinkPublicBeacon";

    [Test]
    public async Task TestBuiMessagesReachBothMachines()
    {
        await SpawnTarget(Transmitter);
        var transmitterComponent = SEntMan.GetComponent<KsDatalinkTransmitterComponent>(STarget!.Value);

        Assert.That(transmitterComponent.Enabled, Is.True, "transmitter should start enabled");

        await Activate();
        Assert.That(IsUiOpen(KsDatalinkTransmitterUiKey.Key), "transmitter BUI failed to open");

        // Each message reproduces a distinct handler that previously Dirty'd the
        // non-networked component; sending them must mutate state without crashing.
        await SendBui(KsDatalinkTransmitterUiKey.Key, new KsDatalinkToggleMessage());
        await SendBui(KsDatalinkTransmitterUiKey.Key, new KsDatalinkSetFrequencyMessage(2500));
        await SendBui(KsDatalinkTransmitterUiKey.Key, new KsDatalinkSetPowerMessage(0.25f));

        Assert.Multiple(() =>
        {
            Assert.That(transmitterComponent.Enabled, Is.False, "the transmitter's toggle message did not flip Enabled");
            Assert.That(transmitterComponent.Frequency, Is.EqualTo(2500), "the transmitter's set-frequency message did not land");
            Assert.That(transmitterComponent.PowerFraction, Is.EqualTo(0.25f).Within(0.0001f), "the transmitter's set-power message did not land");
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(STarget!.Value));
        await RunTicks(2);

        await SpawnTarget(Receiver);
        var receiverComponent = SEntMan.GetComponent<KsDatalinkReceiverComponent>(STarget!.Value);

        Assert.That(receiverComponent.Enabled, Is.True, "receiver should start enabled");

        await Activate();
        Assert.That(IsUiOpen(KsDatalinkReceiverUiKey.Key), "receiver BUI failed to open");

        await SendBui(KsDatalinkReceiverUiKey.Key, new KsDatalinkToggleMessage());
        await SendBui(KsDatalinkReceiverUiKey.Key, new KsDatalinkSetFrequencyMessage(2600));

        Assert.Multiple(() =>
        {
            Assert.That(receiverComponent.Enabled, Is.False, "the receiver's toggle message did not flip Enabled");
            Assert.That(receiverComponent.Frequency, Is.EqualTo(2600), "the receiver's set-frequency message did not land");
        });
    }

    /// <summary>
    ///     The lit layer is the only thing that shows from outside whether one of these has power.
    /// </summary>
    [Test]
    public async Task TestLitLayerFollowsPower([Values(Transmitter, Receiver, PublicBeacon)] string machine)
    {
        await SpawnTarget(machine);
        var powerReceiverSystem = SEntMan.System<PowerReceiverSystem>();

        await Server.WaitPost(() => powerReceiverSystem.SetNeedsPower(STarget!.Value, false));
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(LitLayerVisible(), Is.True, "a powered machine should be lit"));

        await Server.WaitPost(() => powerReceiverSystem.SetNeedsPower(STarget!.Value, true));
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(LitLayerVisible(), Is.False, "a machine without power should be dark"));
    }

    private bool LitLayerVisible()
    {
        var spriteSystem = CEntMan.System<SpriteSystem>();
        Assert.That(spriteSystem.TryGetLayer(CTarget!.Value, PowerDeviceVisualLayers.Powered, out var layer, logMissing: false),
            "the machine has no lit layer");
        return layer!.Visible;
    }
}
