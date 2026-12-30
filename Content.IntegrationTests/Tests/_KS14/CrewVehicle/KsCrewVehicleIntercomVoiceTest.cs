#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Voice;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.CrewVehicle.Interior;
using Content.Server._KS14.Voice;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.CrewVehicle.Intercom;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.Voice;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     A humvee's intercom carries spoken voice from inside out to those around the hull, as far as its voice range, while
///         it is on: heard from the hull, and with a range the client plays it at, which is more than the voice range
///         setting caps everything else at.
/// </summary>
[TestFixture]
[TestOf(typeof(KsVoiceSystem))]
public sealed class KsCrewVehicleIntercomVoiceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _humvee = "KsCrewVehicleHumvee";

    private MapId _outsideMapId;
    private ICommonSession _speaker = default!;
    private EntityUid _hull;
    private EntityUid _speakerUid;
    private EntityUid _listenerUid;

    /// <summary>
    ///     Spawns a humvee with its talker inside and the one real client's listener outside, between the voice range
    ///         setting and the intercom's voice range.
    /// </summary>
    private async Task<float> SetUpAsync()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        await OverrideCVar(Side.Server, KsCCVars.VoiceEnabled, true);
        await OverrideCVar(Side.Server, KsCCVars.VoiceAdminLogBursts, false);
        _speaker = await Server.AddDummySession();

        float distance = 0f;
        await Server.WaitPost(() =>
        {
            _hull = SEntMan.Spawn(_humvee, new MapCoordinates(Vector2.Zero, _outsideMapId));
            var vehicle = SEntity<KsCrewVehicleInteriorComponent>(_hull);
            Assert.That(SEntMan.System<KsCrewVehicleInteriorSystem>().EnsureInterior(vehicle, out var interiorMap), Is.True,
                "precondition: the humvee's interior loads");
            var interiorMapId = SComp<MapComponent>(interiorMap!.Value).MapId;

            var settingRange = Server.CfgMan.GetCVar(KsCCVars.VoiceRange);
            var intercomRange = SComp<KsCrewVehicleIntercomComponent>(_hull).VoiceRange;
            Assert.That(intercomRange, Is.GreaterThan(settingRange), "precondition: the intercom carries further than voice does");
            distance = (settingRange + intercomRange) / 2f;

            // Most of a tile off the anchor, so the hull and the talker are told apart.
            _speakerUid = SEntMan.SpawnEntity("MobHuman", new MapCoordinates(vehicle.Comp.InteriorAnchor + new Vector2(0.9f, 0f), interiorMapId));
            _listenerUid = SEntMan.SpawnEntity("MobHuman", new MapCoordinates(new Vector2(distance, 0f), _outsideMapId));
            Server.PlayerMan.SetAttachedEntity(_speaker, _speakerUid);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, _listenerUid);
            Server.System<KsVoiceSystem>().SetPushToTalk(_speaker.UserId, true);
        });

        await Pair.RunTicksSync(10);
        return distance;
    }

    private async Task<(int Frames, Vector2? Position, float? Range)> TalkAsync()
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

        var frames = playbackSystem.ReceivedFrameCount - before;
        Vector2? position = null;
        float? range = null;
        await Client.WaitPost(() =>
        {
            if (playbackSystem.TryGetHullPosition(speakerNetEntity, out var heardFrom))
                position = heardFrom;
            if (playbackSystem.TryGetHullRange(speakerNetEntity, out var heardRange))
                range = heardRange;
        });
        return (frames, position, range);
    }

    private async Task SetIntercomAsync(bool enabled)
    {
        await Server.WaitPost(() =>
            SEntMan.System<KsCrewVehicleIntercomSystem>().SetEnabled(SEntity<KsCrewVehicleIntercomComponent>(_hull), enabled));
        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     Off, on, off again, and on with the listener past the intercom's own range.
    /// </summary>
    [Test]
    public async Task VoiceIsHeardFarOutsideFromTheHullOnlyWithTheIntercomOn()
    {
        var distance = await SetUpAsync();
        var settingRange = Server.CfgMan.GetCVar(KsCCVars.VoiceRange);

        var off = await TalkAsync();

        await SetIntercomAsync(true);
        var on = await TalkAsync();

        await SetIntercomAsync(false);
        var offAgain = await TalkAsync();

        await SetIntercomAsync(true);
        var onAgain = await TalkAsync();
        var intercomRange = SComp<KsCrewVehicleIntercomComponent>(_hull).VoiceRange;
        await Server.WaitPost(() =>
            SEntMan.System<SharedTransformSystem>().SetMapCoordinates(_listenerUid, new MapCoordinates(new Vector2(intercomRange + 5f, 0f), _outsideMapId)));
        await Pair.RunTicksSync(5);
        var beyond = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(off.Frames, Is.Zero, "off: out of a voice's reach");
            Assert.That(on.Frames, Is.EqualTo(1), "on: heard past a voice's reach");
            Assert.That(on.Position, Is.Not.Null, "from a place the client was told");
            Assert.That(Vector2.Distance(on.Position!.Value, Vector2.Zero), Is.LessThan(0.01f), "the hull, not where the talker sits over it");
            Assert.That(on.Range, Is.EqualTo(SComp<KsCrewVehicleIntercomComponent>(_hull).VoiceRange).Within(0.01f),
                "the client plays it at the intercom's range, which is past the setting's");
            Assert.That(on.Range, Is.GreaterThan(settingRange));
            Assert.That(distance, Is.GreaterThan(settingRange), "the control: it is heard where the setting alone would not carry it");
            Assert.That(offAgain.Frames, Is.Zero, "off again: as usual again");
            Assert.That(onAgain.Frames, Is.EqualTo(1), "precondition: on again, and heard before the listener walks off");
            Assert.That(beyond.Frames, Is.Zero, "on, but not heard past the intercom's own range");
        });
    }
}
