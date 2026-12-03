#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Voice;
using Content.Server._KS14.Voice;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.CrewVehicle.View;
using Content.Shared._KS14.Voice;
using Content.Shared.Buckle;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;
using System.Linq;
using Content.IntegrationTests.Fixtures.Attributes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Voice reaches a listener on the map their eye is on. A view seat targets the occupant's eye at the hull on the
///         world outside while their body sits on the interior's map, and the client plays everything against its eye,
///         so the server places a talker on the eye's map, not the body's.
/// </summary>
[TestFixture]
[TestOf(typeof(KsVoiceSystem))]
public sealed class KsCrewVehicleViewSeatVoiceTest : KsCrewVehicleViewTestBase
{
    private float FarOutside => Server.CfgMan.GetCVar(KsCCVars.VoiceRange) * 8f;

    private enum SpeakerAt
    {
        /// <summary>Outside, beside the hull.</summary>
        Outside,

        /// <summary>Inside the vehicle, standing.</summary>
        InsideStanding,

        /// <summary>Inside the vehicle, in the view seat.</summary>
        InsideViewSeat,
    }

    private VehicleScene _scene = default!;
    private EntityUid _listenerUid;
    private EntityUid _viewSeatUid;
    private ICommonSession _speaker = default!;
    private EntityUid _speakerUid;

    /// <summary>
    ///     The vehicle, the player's mob inside it, and a talker at the given place. The listener is not seated yet.
    /// </summary>
    private async Task SetUpAsync(SpeakerAt speakerAt)
    {
        _scene = await SetUpVehicleAsync();
        await OverrideCVar(Side.Server, KsCCVars.VoiceEnabled, true);
        await OverrideCVar(Side.Server, KsCCVars.VoiceAdminLogBursts, false);
        _speaker = await Server.AddDummySession();

        await Server.WaitPost(() =>
        {
            var interiorMap = SComp<TransformComponent>(_scene.InteriorGrid).MapUid;
            _viewSeatUid = SEntMan.AllEntities<KsCrewVehicleViewSeatComponent>()
                .Single(seat => SComp<TransformComponent>(seat).MapUid == interiorMap)
                .Owner;

            _listenerUid = SEntMan.SpawnAtPosition(MobPrototype, new EntityCoordinates(_scene.InteriorGrid, new Vector2(2f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, _listenerUid);

            _speakerUid = speakerAt == SpeakerAt.Outside
                ? SEntMan.SpawnEntity("MobHuman", new MapCoordinates(_scene.Left, _scene.OutsideMapId))
                : SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(_scene.InteriorGrid, new Vector2(1.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(_speaker, _speakerUid);
            Server.System<KsVoiceSystem>().SetPushToTalk(_speaker.UserId, true);

            if (speakerAt == SpeakerAt.InsideViewSeat)
                Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(_speakerUid, null, _viewSeatUid, popup: false), Is.True);
        });
        await Pair.RunTicksSync(SettleTicks);
    }

    private async Task SeatListenerAsync()
    {
        await Server.WaitPost(() =>
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(_listenerUid, null, _viewSeatUid, popup: false), Is.True));
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitAssertion(() =>
            Assert.That(CComp<EyeComponent>(ToClientUid(_listenerUid)).Target, Is.EqualTo(ToClientUid(_scene.Hull)),
                "precondition: the client's eye is on the hull"));
    }

    private async Task<(int Frames, Vector2? Position, MapId EyeMapId)> TalkAsync()
    {
        var playbackSystem = Client.System<KsVoicePlaybackSystem>();
        var before = playbackSystem.ReceivedFrameCount;

        NetEntity speakerNetEntity = default;
        await Server.WaitPost(() =>
        {
            speakerNetEntity = SEntMan.GetNetEntity(_speakerUid);
            var samples = new short[KsVoiceConstants.MaxChunkSamples];
            var payload = KsVoiceEncoder.Create(KsVoiceCodec.Adpcm, opusBitrate: 32000, opusComplexity: 2).Encode(samples);
            Server.System<KsVoiceSystem>().HandleChunk(new KsVoiceInboundChunk(_speaker.UserId, KsVoiceCodec.Adpcm, payload, StreamStart: false, AbuseTriggered: false));
        });
        await Pair.RunTicksSync(5);

        Vector2? position = null;
        var eyeMapId = MapId.Nullspace;
        await Client.WaitPost(() =>
        {
            if (playbackSystem.TryGetHullPosition(speakerNetEntity, out var heardFrom))
                position = heardFrom;

            eyeMapId = Client.ResolveDependency<IEyeManager>().CurrentEye.Position.MapId;
        });
        return (playbackSystem.ReceivedFrameCount - before, position, eyeMapId);
    }

    private MapCoordinates SpeakerCoordinates()
        => SEntMan.System<SharedTransformSystem>().GetMapCoordinates(_speakerUid);

    /// <summary>
    ///     A talker outside is on the map the seated listener's eye is on, so they are heard from where they stand, not
    ///         from a place over the interior that the client's eye is not on.
    /// </summary>
    [Test]
    public async Task SeatedListenerHearsAnOutsideTalkerWhereTheyStand()
    {
        await SetUpAsync(SpeakerAt.Outside);
        await SeatListenerAsync();

        var near = await TalkAsync();

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetMapCoordinates(_speakerUid,
            new MapCoordinates(new Vector2(FarOutside, 0f), _scene.OutsideMapId)));
        await Pair.RunTicksSync(5);
        var far = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(near.Frames, Is.EqualTo(1), "heard from outside the vehicle");
            Assert.That(near.Position, Is.Null, "from their own entity: it is on the map the listener's eye is on");
            Assert.That(near.EyeMapId, Is.EqualTo(_scene.OutsideMapId), "precondition: the eye is on the world outside");
            Assert.That(far.Frames, Is.Zero, "the control: not heard from far away");
        });
    }

    /// <summary>
    ///     Someone inside is on a map the seated listener's eye is not on, so they are heard from the place over the
    ///         world outside that they sit over.
    /// </summary>
    [Test]
    public async Task SeatedListenerHearsAnInsideTalkerOverTheHull()
    {
        await SetUpAsync(SpeakerAt.InsideStanding);
        await SeatListenerAsync();

        var talk = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(talk.Frames, Is.EqualTo(1), "heard from inside the same vehicle");
            Assert.That(talk.EyeMapId, Is.EqualTo(_scene.OutsideMapId), "precondition: the eye is on the world outside");
            Assert.That(talk.Position, Is.Not.Null, "from a place the client was told, as the talker is on another map than the eye");
            Assert.That(Vector2.Distance(talk.Position!.Value, Interiors.InteriorToWorld(Vehicle(_scene.Hull), SpeakerCoordinates().Position).Position), Is.LessThan(0.01f),
                "the place on the world outside that the talker sits over");
        });
    }

    /// <summary>
    ///     A talker seated at the hull's helm is heard by someone outside from over the hull.
    /// </summary>
    [Test]
    public async Task OutsideListenerHearsASeatedTalkerAtTheHull()
    {
        await SetUpAsync(SpeakerAt.InsideViewSeat);

        // The listener goes outside, beside the hull, and the player's eye follows them.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetMapCoordinates(_listenerUid,
            new MapCoordinates(_scene.Left, _scene.OutsideMapId)));
        await Pair.RunTicksSync(SettleTicks);

        var talk = await TalkAsync();

        var hullPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(_scene.Hull);
        Assert.Multiple(() =>
        {
            Assert.That(talk.Frames, Is.EqualTo(1), "heard beside the vehicle");
            Assert.That(talk.EyeMapId, Is.EqualTo(_scene.OutsideMapId));
            Assert.That(talk.Position, Is.Not.Null);
            Assert.That(Vector2.Distance(talk.Position!.Value, Interiors.InteriorToWorld(Vehicle(_scene.Hull), SpeakerCoordinates().Position).Position), Is.LessThan(0.01f));
            Assert.That(Vector2.Distance(talk.Position.Value, hullPosition), Is.LessThan(3f), "at the hull");
        });
    }

    /// <summary>
    ///     Leaving the seat puts the eye back on the body, and the talker is heard on the interior's map again.
    /// </summary>
    [Test]
    public async Task LeavingTheSeatHearsFromTheBodyAgain()
    {
        await SetUpAsync(SpeakerAt.Outside);
        await SeatListenerAsync();
        var seated = await TalkAsync();

        await Server.WaitPost(() => SEntMan.System<SharedBuckleSystem>().Unbuckle((_listenerUid, null), null));
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitAssertion(() =>
            Assert.That(CComp<EyeComponent>(ToClientUid(_listenerUid)).Target, Is.Null, "precondition: the client's eye is back on the body"));

        var standing = await TalkAsync();

        var interiorMapId = SEntMan.GetComponent<TransformComponent>(_listenerUid).MapID;
        Assert.Multiple(() =>
        {
            Assert.That(seated.Position, Is.Null, "seated: heard from the talker's own entity");
            Assert.That(standing.Frames, Is.EqualTo(1), "heard standing inside, beside the vehicle");
            Assert.That(standing.EyeMapId, Is.EqualTo(interiorMapId), "the eye is on the interior again");
            Assert.That(Vector2.Distance(standing.Position!.Value, Interiors.WorldToInterior(Vehicle(_scene.Hull), SpeakerCoordinates().Position)), Is.LessThan(0.01f),
                "over the interior: the same place the talker is outside");
        });
    }
}
