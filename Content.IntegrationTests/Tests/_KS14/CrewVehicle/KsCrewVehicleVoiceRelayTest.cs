#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Voice;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests._KS14.Voice;
using Content.Server._KS14.CrewVehicle.Interior;
using Content.Server._KS14.Voice;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.CrewVehicle.Interior;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Spoken voice carries through a crew vehicle's hull as written speech does: someone inside is heard beside the
///         vehicle and the other way round, both within the voice range measured in the world outside. The server picks
///         the listeners and says where each hears the talker from, and the client plays from there.
/// </summary>
[TestFixture]
[TestOf(typeof(KsVoiceSystem))]
public sealed class KsCrewVehicleVoiceRelayTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _hull = "KsCrewVehicleVoiceTestHull";

    // The anchor is the interior point over the hull's centre.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsCrewVehicleVoiceTestHull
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

    private static readonly Vector2 Anchor = new(2.5f, 3f);

    /// <summary>
    ///     Beyond any voice, whatever the range is set to: well past it, for the control.
    /// </summary>
    private float FarOutside => Server.CfgMan.GetCVar(KsCCVars.VoiceRange) * 8f;

    private MapId _outsideMapId;
    private ICommonSession _speaker = default!;
    private EntityUid _speakerUid;
    private EntityUid _listenerUid;

    private async Task<(EntityUid Hull, MapId InteriorMapId)> SpawnHullAsync(Vector2 position)
    {
        EntityUid hull = default;
        MapId interiorMapId = default;
        await Server.WaitPost(() =>
        {
            hull = SEntMan.Spawn(_hull, new MapCoordinates(position, _outsideMapId));
            Assert.That(SEntMan.System<KsCrewVehicleInteriorSystem>().EnsureInterior(SEntity<KsCrewVehicleInteriorComponent>(hull), out var interiorMap), Is.True);
            interiorMapId = SComp<MapComponent>(interiorMap!.Value).MapId;
        });
        return (hull, interiorMapId);
    }

    /// <summary>
    ///     Spawns the talker and the one real client's listener, at the given places.
    /// </summary>
    private async Task PlaceAsync(MapCoordinates speakerAt, MapCoordinates listenerAt)
    {
        await OverrideCVar(Side.Server, KsCCVars.VoiceEnabled, true);
        await OverrideCVar(Side.Server, KsCCVars.VoiceAdminLogBursts, false);

        _speaker = await Server.AddDummySession();
        await Server.WaitPost(() =>
        {
            _speakerUid = SEntMan.SpawnEntity("MobHuman", speakerAt);
            _listenerUid = SEntMan.SpawnEntity("MobHuman", listenerAt);
            Server.PlayerMan.SetAttachedEntity(_speaker, _speakerUid);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, _listenerUid);
            Server.System<KsVoiceSystem>().SetPushToTalk(_speaker.UserId, true);
        });

        await Pair.RunTicksSync(10);
    }

    private async Task MoveAsync(EntityUid uid, MapCoordinates to)
    {
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetMapCoordinates(uid, to));
        await Pair.RunTicksSync(5);
    }

    /// <summary>
    ///     The talker says one chunk. Returns how many frames the client received for it, and where it was told the talker
    ///         is, if it was told.
    /// </summary>
    private async Task<(int Frames, Vector2? Position)> TalkAsync()
    {
        var playbackSystem = Client.System<KsVoicePlaybackSystem>();
        var before = playbackSystem.ReceivedFrameCount;

        NetEntity speakerNetEntity = default;
        await Server.WaitPost(() =>
        {
            speakerNetEntity = SEntMan.GetNetEntity(_speakerUid);
            KsVoiceTestChunk.Send(Server.System<KsVoiceSystem>(), _speaker.UserId);
        });
        await Pair.RunTicksSync(5);

        var frames = playbackSystem.ReceivedFrameCount - before;
        Vector2? position = null;
        await Client.WaitPost(() =>
        {
            if (playbackSystem.TryGetHullPosition(speakerNetEntity, out var heardFrom))
                position = heardFrom;
        });
        return (frames, position);
    }

    private Entity<KsCrewVehicleInteriorComponent> Vehicle(EntityUid hull) => SEntity<KsCrewVehicleInteriorComponent>(hull);

    [Test]
    public async Task VoiceInsideIsHeardBesideTheVehicle()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (_, interiorMapId) = await SpawnHullAsync(Vector2.Zero);
        await PlaceAsync(new MapCoordinates(Anchor, interiorMapId), new MapCoordinates(new Vector2(3f, 0f), _outsideMapId));

        var near = await TalkAsync();

        await MoveAsync(_listenerUid, new MapCoordinates(new Vector2(FarOutside, 0f), _outsideMapId));
        var far = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(near.Frames, Is.EqualTo(1), "heard beside the vehicle");
            Assert.That(near.Position, Is.Not.Null, "from a place the client was told, as the talker is on a map it does not stand on");
            Assert.That(Vector2.Distance(near.Position!.Value, Vector2.Zero), Is.LessThan(0.01f), "the talker sits over the hull's centre");
            Assert.That(far.Frames, Is.Zero, "the control: not heard far away");
        });
    }

    [Test]
    public async Task VoiceBesideTheVehicleIsHeardInside()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (hull, interiorMapId) = await SpawnHullAsync(Vector2.Zero);
        await PlaceAsync(new MapCoordinates(new Vector2(3f, 0f), _outsideMapId), new MapCoordinates(Anchor, interiorMapId));

        var near = await TalkAsync();

        await MoveAsync(_speakerUid, new MapCoordinates(new Vector2(FarOutside, 0f), _outsideMapId));
        var far = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(near.Frames, Is.EqualTo(1), "heard inside, from what is said beside the vehicle");
            Assert.That(near.Position, Is.Not.Null);

            // On the interior's own map, as far from the listener as the talker is from the hull's centre outside.
            Assert.That(Vector2.Distance(near.Position!.Value, Anchor), Is.EqualTo(3f).Within(0.01f));
            Assert.That(near.Position.Value, Is.EqualTo(SEntMan.System<KsSharedCrewVehicleInteriorSystem>().WorldToInterior(Vehicle(hull), new Vector2(3f, 0f))),
                "the place over the interior that the talker sits over outside");
            Assert.That(far.Frames, Is.Zero, "the control: not heard from far away");
        });
    }

    [Test]
    public async Task VoiceIsHeardBetweenTwoVehicles()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (_, firstInterior) = await SpawnHullAsync(Vector2.Zero);
        var (_, secondInterior) = await SpawnHullAsync(new Vector2(6f, 0f));
        await PlaceAsync(new MapCoordinates(Anchor, firstInterior), new MapCoordinates(Anchor, secondInterior));

        var near = await TalkAsync();

        await MoveAsync(_listenerUid, new MapCoordinates(Anchor + new Vector2(1f, 0f), secondInterior));
        var nearer = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(near.Frames, Is.EqualTo(1), "heard from one vehicle to another, six tiles apart");
            Assert.That(near.Position, Is.Not.Null);
            Assert.That(Vector2.Distance(near.Position!.Value, Anchor), Is.EqualTo(6f).Within(0.01f),
                "as far from the listener, on their own interior, as the talker is across the world");
            Assert.That(nearer.Frames, Is.EqualTo(1));
            Assert.That(Vector2.Distance(nearer.Position!.Value, Anchor + new Vector2(1f, 0f)), Is.EqualTo(5f).Within(0.01f),
                "and follows the listener as they move");
        });
    }

    /// <summary>
    ///     Voice on the same map is relayed as ever, with no position: the talker is heard from their own entity.
    ///         With no vehicle between them, two maps stay apart: nothing is heard across them.
    /// </summary>
    [Test]
    public async Task VoiceOnTheSameMapIsHeardFromTheTalker()
    {
        _outsideMapId = (await Pair.CreateTestMap()).MapId;
        var (_, interiorMapId) = await SpawnHullAsync(Vector2.Zero);
        await PlaceAsync(new MapCoordinates(Anchor, interiorMapId), new MapCoordinates(Anchor + new Vector2(1f, 0f), interiorMapId));

        var talk = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(talk.Frames, Is.EqualTo(1), "heard inside the same vehicle");
            Assert.That(talk.Position, Is.Null, "from the talker themself");
        });

        // The same two people with no vehicle about, first together, then on two maps as far apart as ever.
        var emptyMapId = (await Pair.CreateTestMap()).MapId;
        var otherMapId = (await Pair.CreateTestMap()).MapId;
        await MoveAsync(_speakerUid, new MapCoordinates(Vector2.Zero, emptyMapId));
        await MoveAsync(_listenerUid, new MapCoordinates(Vector2.Zero, emptyMapId));
        var together = await TalkAsync();
        await MoveAsync(_listenerUid, new MapCoordinates(Vector2.Zero, otherMapId));
        var apart = await TalkAsync();

        Assert.Multiple(() =>
        {
            Assert.That(together.Frames, Is.EqualTo(1), "control: heard on the same map, with no vehicle on it");
            Assert.That(apart.Frames, Is.Zero, "not heard on another map, with no vehicle between them");
        });
    }
}
