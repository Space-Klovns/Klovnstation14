#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.DeviceLinking.Systems;
using Content.Shared._KS14.Signal.SignalSpeaker;
using Content.Shared._KS14.Signal.SignalSpeaker.EntitySystems;
using Content.Shared.DeviceLinking;
using Content.Shared.Examine;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Signal;

/// <summary>
///     A signal speaker says what a player typed into it once it is signalled.
/// </summary>
[TestOf(typeof(SharedSignalSpeakerSystem))]
public sealed class KsSignalSpeakerTest : InteractionTest
{
    private static readonly EntProtoId Speaker = "SignalSpeaker";
    private static readonly EntProtoId Button = "SignalButton";
    private static readonly ProtoId<SourcePortPrototype> PressedPort = "Pressed";
    private static readonly ProtoId<SinkPortPrototype> TriggerPort = "Trigger";

    /// <summary>
    ///     A bracket is what markup starts with, so it is also what a text shown as markup chokes on.
    /// </summary>
    [Test]
    public async Task SaysWhatWasTypedWhenSignalled()
    {
        const string text = "Shift 2 [red alert";

        var speaker = ToServer(await PlaceInHands(Speaker));
        await UseInHand();
        await RunTicks(5);
        await SendBui(SignalSpeakerUiKey.Key, new SignalSpeakerTextChangedMessage(text), SEntMan.GetNetEntity(speaker));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ExamineSystemShared>().GetExamineText(speaker, SPlayer).ToString(), Does.Contain(text),
                "examining the speaker should show the text as it was typed");
        });

        await SendBui(SignalSpeakerUiKey.Key, new SignalSpeakerApplyMessage(), SEntMan.GetNetEntity(speaker));

        var probe = SEntMan.System<KsSignalSpeakerProbeSystem>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(probe.Spoken.Where(spoken => spoken.Uid == speaker), Is.Empty, "it spoke before it was signalled");

            var button = SEntMan.SpawnEntity(Button, SEntMan.GetCoordinates(PlayerCoords));
            var deviceLinkSystem = SEntMan.System<DeviceLinkSystem>();
            deviceLinkSystem.SaveLinks(null, button, speaker, [(PressedPort, TriggerPort)]);
            deviceLinkSystem.InvokePort(button, PressedPort);
        });

        for (var waited = 0; waited < 60 && probe.Spoken.All(spoken => spoken.Uid != speaker); waited++)
            await RunTicks(1);

        await Server.WaitAssertion(() =>
            Assert.That(probe.Spoken.Where(spoken => spoken.Uid == speaker).Select(spoken => spoken.Message), Has.One.Contains(text),
                "a signal should make it say the text that was applied"));
    }
}
