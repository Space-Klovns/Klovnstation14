#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.CrewVehicle.Chat;
using Content.Server._KS14.CrewVehicle.Interior;
using Content.Server.Chat.Systems;
using Content.Shared._KS14.CrewVehicle.Intercom;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Chat;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     A humvee's intercom carries what is said inside it out to those around the hull, as far as its chat range, while
///         it is on, and whispers are left as they were. The ranges come from the hull's own component.
/// </summary>
/// <remarks>
///     Mostly raises the chat system's recipient event directly, as <see cref="KsCrewVehicleChatRelayTest"/> does, with
///         every listener a dummy session; one test sends through the chat system to the connected client.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsCrewVehicleChatRelaySystem))]
public sealed class KsCrewVehicleIntercomChatTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _humvee = "KsCrewVehicleHumvee";
    private readonly EntProtoId _mob = "KsCrewVehicleIntercomChatTestMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsCrewVehicleIntercomChatTestMob
  components:
  - type: MobState
";

    private MapId _outsideMapId;

    private async Task<(EntityUid Hull, EntityUid Speaker)> SpawnHumveeWithSpeakerAsync(Vector2 position)
    {
        EntityUid hull = default;
        EntityUid speaker = default;
        await Server.WaitPost(() =>
        {
            hull = SEntMan.Spawn(_humvee, new MapCoordinates(position, _outsideMapId));
            var vehicle = SEntity<KsCrewVehicleInteriorComponent>(hull);
            Assert.That(SEntMan.System<KsCrewVehicleInteriorSystem>().EnsureInterior(vehicle, out var interiorMap), Is.True,
                "precondition: the humvee's interior loads");
            var interiorMapId = SComp<MapComponent>(interiorMap!.Value).MapId;
            // Not on the anchor, which is over the hull's centre, but most of a tile off it and still on the floor, so that the
            //      hull and the speaker are told apart.
            speaker = SEntMan.Spawn(_mob, new MapCoordinates(vehicle.Comp.InteriorAnchor + new Vector2(0.9f, 0f), interiorMapId));
        });
        return (hull, speaker);
    }

    private async Task<ICommonSession> AddListenerAsync(MapCoordinates position)
    {
        var session = await Server.AddDummySession();
        await Server.WaitPost(() =>
            Server.PlayerMan.SetAttachedEntity(session, SEntMan.Spawn(_mob, position)));
        return session;
    }

    private Dictionary<ICommonSession, ChatSystem.ICChatRecipientData> Recipients(EntityUid speaker, float voiceRange, ChatChannel channel)
    {
        var recipients = new Dictionary<ICommonSession, ChatSystem.ICChatRecipientData>();
        SEntMan.EventBus.RaiseEvent(EventSource.Local, new ExpandICChatRecipientsEvent(speaker, voiceRange, recipients, Channel: channel));
        return recipients;
    }

    private void SetIntercom(EntityUid hull, bool enabled)
    {
        SEntMan.System<KsCrewVehicleIntercomSystem>().SetEnabled(SEntity<KsCrewVehicleIntercomComponent>(hull), enabled);
    }

    [Test]
    public async Task SpeechIsHeardFarOutsideOnlyWithTheIntercomOn()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (hull, speaker) = await SpawnHumveeWithSpeakerAsync(Vector2.Zero);
        var chatRange = SComp<KsCrewVehicleIntercomComponent>(hull).ChatRange;

        // Past the voice's own reach, within the intercom's; and past the intercom's.
        var distance = (SharedChatSystem.VoiceRange + chatRange) / 2f;
        Assert.That(distance, Is.GreaterThan(SharedChatSystem.VoiceRange), "precondition: the intercom reaches further than a voice");
        var heard = await AddListenerAsync(new MapCoordinates(new Vector2(distance, 0f), _outsideMapId));
        var beyond = await AddListenerAsync(new MapCoordinates(new Vector2(chatRange + 5f, 0f), _outsideMapId));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Local), Does.Not.ContainKey(heard), "off: a voice carries no further than usual");

            SetIntercom(hull, true);
            var recipients = Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Local);
            Assert.That(recipients, Contains.Key(heard), "on: heard past a voice's reach");
            Assert.That(recipients[heard].Range, Is.EqualTo(distance).Within(0.01f), "as far off as they stand from the hull, where it comes out");
            Assert.That(recipients, Does.Not.ContainKey(beyond), "the control: not past the intercom's own range");

            SetIntercom(hull, false);
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Local), Does.Not.ContainKey(heard), "off again: as usual again");
        });
    }

    [Test]
    public async Task LoocAndEmotesAreNotAmplified()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (hull, speaker) = await SpawnHumveeWithSpeakerAsync(Vector2.Zero);
        var chatRange = SComp<KsCrewVehicleIntercomComponent>(hull).ChatRange;
        var distance = (SharedChatSystem.VoiceRange + chatRange) / 2f;
        Assert.That(distance, Is.GreaterThan(SharedChatSystem.VoiceRange), "precondition: the intercom reaches further than a voice");
        var heard = await AddListenerAsync(new MapCoordinates(new Vector2(distance, 0f), _outsideMapId));

        await Server.WaitAssertion(() =>
        {
            SetIntercom(hull, true);
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Local), Contains.Key(heard),
                "the control: speech is heard at the amplified range");
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.LOOC), Does.Not.ContainKey(heard),
                "LOOC shares speech's range, and is not amplified");
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Emotes), Does.Not.ContainKey(heard),
                "an emote shares speech's range, and is not amplified");
        });
    }

    [Test]
    public async Task WhispersAreNotAmplified()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (hull, speaker) = await SpawnHumveeWithSpeakerAsync(Vector2.Zero);
        Assert.That(SComp<KsCrewVehicleIntercomComponent>(hull).ChatRange, Is.GreaterThan(SharedChatSystem.WhisperMuffledRange + 2f),
            "precondition: the intercom reaches past a whisper");
        var near = await AddListenerAsync(new MapCoordinates(new Vector2(SharedChatSystem.WhisperMuffledRange - 2f, 0f), _outsideMapId));
        var far = await AddListenerAsync(new MapCoordinates(new Vector2(SharedChatSystem.WhisperMuffledRange + 2f, 0f), _outsideMapId));

        await Server.WaitAssertion(() =>
        {
            SetIntercom(hull, true);
            var recipients = Recipients(speaker, SharedChatSystem.WhisperMuffledRange, ChatChannel.Whisper);
            Assert.That(recipients, Contains.Key(near), "the control: a whisper is heard close by through the hull");
            Assert.That(recipients, Does.Not.ContainKey(far), "a whisper does not go out through the loudspeaker");
        });
    }

    /// <summary>
    ///     Through the chat system itself, which tells the relay the channel: speech reaches the client listening outside,
    ///         a whisper and an emote, sent the same way, do not.
    /// </summary>
    [TestCase(InGameICChatType.Speak, true)]
    [TestCase(InGameICChatType.Whisper, false)]
    [TestCase(InGameICChatType.Emote, false)]
    public async Task OnlySpeechSentThroughTheChatSystemIsAmplified(InGameICChatType chatType, bool amplified)
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (hull, speaker) = await SpawnHumveeWithSpeakerAsync(Vector2.Zero);
        var chatRange = SComp<KsCrewVehicleIntercomComponent>(hull).ChatRange;
        var distance = (SharedChatSystem.VoiceRange + chatRange) / 2f;
        Assert.That(distance, Is.GreaterThan(SharedChatSystem.VoiceRange), "precondition: the intercom reaches further than a voice");

        var speakerNetEntity = NetEntity.Invalid;
        await Server.WaitPost(() =>
        {
            Server.PlayerMan.SetAttachedEntity(ServerSession!, SEntMan.Spawn(_mob, new MapCoordinates(new Vector2(distance, 0f), _outsideMapId)));
            speakerNetEntity = SEntMan.GetNetEntity(speaker);
            SetIntercom(hull, true);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
            SEntMan.System<ChatSystem>().TrySendInGameICMessage(speaker, "testing", chatType, hideChat: false,
                hideLog: true, checkRadioPrefix: false, ignoreActionBlocker: true));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var history = Client.Resolve<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
            Assert.That(history.Exists(row => row.Msg.SenderEntity == speakerNetEntity), Is.EqualTo(amplified),
                amplified ? "speech goes out through the loudspeaker" : $"{chatType} does not go out through the loudspeaker");
        });
    }

    [Test]
    public async Task AnotherVehicleInsideHearsTheAmplifiedSpeech()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (hull, speaker) = await SpawnHumveeWithSpeakerAsync(Vector2.Zero);
        var chatRange = SComp<KsCrewVehicleIntercomComponent>(hull).ChatRange;
        var distance = (SharedChatSystem.VoiceRange + chatRange) / 2f;
        Assert.That(distance, Is.GreaterThan(SharedChatSystem.VoiceRange), "precondition: the intercom reaches further than a voice");

        // The occupant of a second vehicle, parked beyond a voice's reach but inside the intercom's.
        var (_, otherSpeaker) = await SpawnHumveeWithSpeakerAsync(new Vector2(distance, 0f));
        var listener = await Server.AddDummySession();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(listener, otherSpeaker));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsCrewVehicleOccupantComponent>(otherSpeaker), Is.True, "precondition: inside the other vehicle");
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Local), Does.Not.ContainKey(listener), "off: out of earshot");

            SetIntercom(hull, true);
            Assert.That(Recipients(speaker, SharedChatSystem.VoiceRange, ChatChannel.Local), Contains.Key(listener), "on: heard inside the other vehicle");
        });
    }
}
