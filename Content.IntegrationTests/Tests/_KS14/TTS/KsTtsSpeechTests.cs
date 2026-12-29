using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.CrewVehicle.Interior;
using Content.Server._KS14.NPC.Voices;
using Content.Server._KS14.TTS;
using Content.Server.Chat.Systems;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.TTS;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Server.NPC;
using Robust.Client;
using Robust.Shared;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;
using ClientTtsSystem = Content.Client._KS14.TTS.TtsSystem;

namespace Content.IntegrationTests.Tests._KS14.TTS;

/// <summary>
///     Lines spoken in game: rate-limited per speaker, cut to length, and played by clients in either codec.
/// </summary>
[TestOf(typeof(TtsSystem))]
public sealed class KsTtsSpeechTests : GameTest
{
    // Destructive: turning TTS on sets the server's preview manager baking, and it keeps the result.
    public override PoolSettings PoolSettings => new() { Connected = true, Destructive = true };

    private const string Voice = "en_GB-alan-medium";

    /// <summary>
    ///     A real string: ids in a prototype are checked, those of tests included.
    /// </summary>
    private const string RecordedLine = "ks-operative-nt-line-sacrifice-4";
    private const string UnrecordedLine = "ks-tts-test-unrecorded";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: npcVoiceSet
  id: KsTtsTestVoiceSet

- type: npcVoiceRecording
  id: KsTtsTestRecording
  lines:
    {RecordedLine}: /Audio/Voice/Talk/lizard.ogg

- type: entity
  parent: MobHuman
  id: KsTtsTestRecordedNpc
  components:
  - type: NpcVoiceSet
    set: KsTtsTestVoiceSet
    speaker: KsTtsTestRecording

- type: entity
  id: KsTtsTestHull
  components:
  - type: KsCrewVehicleInterior
    interiorPath: /Maps/Test/_KS14/CrewVehicle/basic.yml
    interiorAnchor: 2.5,3
    doorways:
      left:
        offset: 1,0
      right:
        offset: -1,0
";

    private KsFakeTtsEndpoint _endpoint = default!;
    private EntityUid _speakerUid;
    private EntityUid _listenerUid;
    private MapCoordinates _origin;

    [SetUp]
    public async Task SetUpSpeaker()
    {
        using var vorbisStream = Server.ResolveDependency<IResourceManager>().ContentFileRead(new ResPath("/Audio/Voice/Talk/lizard.ogg"));
        using var vorbisBytes = new System.IO.MemoryStream();
        await vorbisStream.CopyToAsync(vorbisBytes);
        _endpoint = new KsFakeTtsEndpoint(vorbisBytes.ToArray());

        await OverrideCVar(Side.Server, KsCCVars.TtsEndpoint, _endpoint.Url);
        await OverrideCVar(Side.Server, KsCCVars.TtsEnabled, true);

        var map = await Pair.CreateTestMap();
        _origin = map.MapCoords;
        await Server.WaitPost(() =>
        {
            _speakerUid = SEntMan.SpawnEntity("MobHuman", _origin);
            _listenerUid = SEntMan.SpawnEntity("MobHuman", _origin.Offset(new Vector2(1f, 0f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, _listenerUid);
        });

        await Pair.RunTicksSync(10);
    }

    [TearDown]
    public void TearDownEndpoint()
    {
        _endpoint.Dispose();
    }

    private Task Say(string text)
        => Server.WaitPost(() => Server.System<TtsSystem>().TrySpeak(_speakerUid, Voice, text));

    /// <summary>
    ///     Ticks and waits, since the endpoint answers in real time off the game thread.
    /// </summary>
    private async Task Settle(int rounds = 20)
    {
        for (var i = 0; i < rounds; i++)
        {
            await Pair.RunTicksSync(2);
            await Task.Delay(10);
        }
    }

    /// <summary>
    ///     One speaker's lines in a row: one with nothing to voice, which leaves them free to talk, the line right after
    ///         it, one too soon after that, and a long one once the cooldown has passed.
    /// </summary>
    [Test]
    public async Task CooldownLimitsBurstsOfVoicedLines()
    {
        var longLine = string.Concat(Enumerable.Range(0, 8).Select(i => $"word{i}ten "));
        Assert.That(longLine, Has.Length.GreaterThan(60), "precondition: the long line is over the limit");

        await Say("\U0001F600 \U0001F600");
        await Say("right after");
        await Pair.RunTicksSync(3);
        await Say("second line, too soon");
        await Settle();

        // The cooldown is 0.5 s plus 21 ms per character; a few seconds is well clear of it.
        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Say(longLine);
        await Settle();

        Assert.Multiple(() =>
        {
            Assert.That(_endpoint.RequestsFor("right after"), Has.Count.EqualTo(1),
                "a line with nothing to voice sends nothing and leaves the speaker free to talk");
            Assert.That(_endpoint.RequestsFor("second line, too soon"), Is.Empty,
                "a line a few ticks after the last one is inside the cooldown");
            var longRequests = _endpoint.Requests.Where(request => request.Text.StartsWith("word0ten")).Select(request => request.Text).ToList();
            Assert.That(longRequests, Has.Count.EqualTo(1), "once the cooldown has passed, lines are voiced again");
            Assert.That(longRequests, Has.All.EqualTo(longLine[..50]), "a long line is cut to its first 50 characters");
        });
    }

    [TestCase("latin", "Hi 42, ok! ab 5")]
    [TestCase("cyrillic", "Привет 42, ! 5")]
    [TestCase("both", "Hi Привет 42, ok! ab 5")]
    public async Task LinesKeepOnlyTheAlphabetDigitsAndPunctuation(string alphabet, string voiced)
    {
        await OverrideCVar(Side.Server, KsCCVars.TtsAlphabet, alphabet);

        // An emoji, a combining strikethrough (zalgo) and a symbol, among two scripts.
        await Say("Hi  Привет 42, ok! \U0001F600 a̶b $5");
        await Settle();

        // RequestsFor, since the preview manager is asking the same endpoint for its own lines.
        Assert.That(_endpoint.RequestsFor(voiced), Has.Count.EqualTo(1));
    }

    private async Task<int> ClientPlayedClips()
    {
        var count = 0;
        await Client.WaitPost(() => count = Client.System<ClientTtsSystem>().PlayedClipCount);
        return count;
    }

    // The whisper ranges are 2 tiles clear and 5 muffled.
    [TestCase(1f, false, InGameICChatType.Whisper, true)]
    [TestCase(4f, false, InGameICChatType.Whisper, false)]
    [TestCase(4f, true, InGameICChatType.Whisper, true)]
    [TestCase(500f, true, InGameICChatType.Whisper, false)] // an observer reads it in chat, but is too far to hear it
    [TestCase(4f, false, InGameICChatType.Speak, true)]
    // Kept out of chat, a whisper reaches nobody, while speech still shows over the speaker's head.
    [TestCase(1f, false, InGameICChatType.Whisper, false, true)]
    [TestCase(1f, false, InGameICChatType.Speak, true, true)]
    public async Task WhispersAreVoicedOnlyForThoseWhoHearTheWords(float distance, bool observer, InGameICChatType chatType, bool heard, bool hideChat = false)
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true); // off in tests, which makes everybody near
        await Server.WaitPost(() =>
        {
            Server.System<SharedTransformSystem>().SetMapCoordinates(_listenerUid, _origin.Offset(new Vector2(distance, 0f)));
            if (observer)
                SEntMan.EnsureComponent<GhostHearingComponent>(_listenerUid);
        });
        await Pair.RunTicksSync(5);

        var before = await ClientPlayedClips();
        await Server.WaitPost(() => Server.System<ChatSystem>()
            .TrySendInGameICMessage(_speakerUid, "a quiet word", chatType, hideChat: hideChat));
        await Settle(50);

        Assert.That(_endpoint.Requests.Any(request => request.Text.Contains("quiet word")), "the line reached TTS");
        Assert.That(await ClientPlayedClips() - before, Is.EqualTo(heard ? 1 : 0));
    }

    /// <summary>
    ///     A whisper beside a crew vehicle is read by those inside, who are on another map: a sound at the whisperer
    ///         reaches only those who look out from the hull.
    /// </summary>
    [Test]
    public async Task WhispersReachVehiclePassengersOnlyThroughTheHullsEye([Values] bool lookingOut)
    {
        await Server.WaitPost(() =>
        {
            var hullUid = SEntMan.SpawnEntity("KsTtsTestHull", _origin);
            Assert.That(Server.System<KsCrewVehicleInteriorSystem>().EnsureInterior(SEntity<KsCrewVehicleInteriorComponent>(hullUid), out var interiorMap));
            var transformSystem = Server.System<SharedTransformSystem>();
            transformSystem.SetMapCoordinates(_listenerUid, new MapCoordinates(new Vector2(2.5f, 3f), SComp<MapComponent>(interiorMap!.Value).MapId));
            if (lookingOut)
                Server.System<SharedEyeSystem>().SetTarget(_listenerUid, hullUid);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() => Assert.That(
            Server.System<ChatSystem>().KsGetClearWhisperListeners(_speakerUid, ChatTransmitRange.Normal).Select(listener => listener.Session),
            Does.Contain(ServerSession), "precondition: the passenger reads the whisper"));

        var before = await ClientPlayedClips();
        await Server.WaitPost(() => Server.System<ChatSystem>()
            .TrySendInGameICMessage(_speakerUid, "a quiet word", InGameICChatType.Whisper, hideChat: false));
        await Settle(50);

        Assert.That(_endpoint.Requests.Any(request => request.Text.Contains("quiet word")), "precondition: the line reached TTS");
        Assert.That(await ClientPlayedClips() - before, Is.EqualTo(lookingOut ? 1 : 0), "clips sent to the passenger");
    }

    /// <summary>
    ///     Requests for the two test lines. They have no locale string, so their ids are what is said.
    /// </summary>
    private int RequestsNaming(string line)
        => _endpoint.Requests.Count(request => request.Text.Contains(line, StringComparison.OrdinalIgnoreCase));

    [Test]
    public async Task RecordedLinesAreNotVoiced([Values] bool fromHtn)
    {
        var npcUid = EntityUid.Invalid;
        await Server.WaitPost(() => npcUid = SEntMan.SpawnEntity("KsTtsTestRecordedNpc", _origin));
        await Pair.RunTicksSync(5);

        // Back to back: the refused line must not have cost the speaker a cooldown either.
        await Server.WaitPost(() =>
        {
            Speak(npcUid, RecordedLine, fromHtn);
            Speak(npcUid, UnrecordedLine, fromHtn);
        });
        await Settle();

        var recordedText = Server.ResolveDependency<ILocalizationManager>().GetString(RecordedLine);
        Assert.Multiple(() =>
        {
            Assert.That(RequestsNaming(recordedText), Is.Zero, "the line has a clip of its own");
            Assert.That(RequestsNaming(UnrecordedLine), Is.EqualTo(1), "a line without a clip is still voiced");
        });
    }

    private void Speak(EntityUid npcUid, string line, bool fromHtn)
    {
        if (!fromHtn)
        {
            Server.System<NpcVoiceSystem>().SpeakLine(npcUid, line);
            return;
        }

        var speakOperator = new SpeakOperator
        {
            Speech = new SpeakOperator.SpeakOperatorSpeech.SingleSpeakOperatorSpeech { Line = line },
        };
        var systemManager = Server.ResolveDependency<IEntitySystemManager>();
        systemManager.DependencyCollection.InjectDependencies(speakOperator, oneOff: true);
        speakOperator.Initialize(systemManager);

        var blackboard = new NPCBlackboard();
        blackboard.SetValue(NPCBlackboard.Owner, npcUid);
        speakOperator.Update(blackboard, 0f);
    }

    [Test]
    public async Task CachedClipsAreDroppedWhenTheRoundEnds()
    {
        for (var i = 0; i < 2; i++)
        {
            await Say("once a round");
            await Pair.RunTicksSync(Server.Timing.TickRate * 3);
            await Settle();
        }

        Assert.That(_endpoint.RequestsFor("once a round"), Has.Count.EqualTo(1), "a repeated line comes from the cache");

        await Server.WaitPost(() => SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent()));
        await Say("once a round");
        await Settle();

        Assert.That(_endpoint.RequestsFor("once a round"), Has.Count.EqualTo(2), "the cache is emptied at round restart");
    }

    [Test]
    public async Task CooldownWaitsWhileTheSpeakerIsPaused()
    {
        await Say("a fairly long line, so its cooldown is long too");
        await Server.WaitPost(() => Server.System<MetaDataSystem>().SetEntityPaused(_speakerUid, true));
        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitPost(() => Server.System<MetaDataSystem>().SetEntityPaused(_speakerUid, false));
        await Say("straight after");
        await Settle();

        Assert.That(_endpoint.RequestsFor("straight after"), Is.Empty, "the pause doesn't count towards the cooldown");
    }

    // An Opus clip is still being decoded when the client disconnects; a Vorbis one is already queued.
    [TestCase(TtsCodec.Opus)]
    [TestCase(TtsCodec.Vorbis)]
    public async Task NoClipOutlivesADisconnect(TtsCodec codec)
    {
        var data = KsTtsFixtures.ReferenceOggOpus;
        if (codec == TtsCodec.Vorbis)
        {
            using var stream = Server.ResolveDependency<IResourceManager>().ContentFileRead(new ResPath("/Audio/Voice/Talk/lizard.ogg"));
            data = stream.CopyToArray();
        }

        var speakerNetEntity = SEntMan.GetNetEntity(_speakerUid);
        ClientTtsSystem clientSystem = null!;

        await Client.WaitPost(() =>
        {
            clientSystem = Client.System<ClientTtsSystem>();
            CEntMan.EventBus.RaiseEvent(EventSource.Network,
                new PlayTtsEvent(speakerNetEntity, data, TtsFilteredCategory.DontProcess, codec));
            Client.ResolveDependency<IBaseClient>().DisconnectFromServer("test");
        });

        // The decode runs off the game thread, so give it real time to come back.
        await Settle();

        Assert.That(clientSystem.QueuedClipCount, Is.Zero);
    }

    [Test]
    public async Task ClientsPlayBothCodecs([Values("vorbis", "opus", "transcode")] string codec)
    {
        await OverrideCVar(Side.Server, KsCCVars.TtsCodec, codec);

        var before = 0;
        await Client.WaitPost(() => before = Client.System<ClientTtsSystem>().PlayedClipCount);

        await Say($"a line in {codec}");

        var played = 0;
        for (var round = 0; round < 200 && played == 0; round++)
        {
            await Pair.RunTicksSync(2);
            await Task.Delay(10);
            await Client.WaitPost(() => played = Client.System<ClientTtsSystem>().PlayedClipCount - before);
        }

        Assert.That(played, Is.EqualTo(1), $"the client decoded and played a {codec} clip");
    }
}
