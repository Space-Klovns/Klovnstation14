#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Audio.SightSound;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Audio.SightSound;
using Robust.Client.GameObjects;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Audio.SightSound;

/// <summary>
///     The sound a client hears while its player has line of sight to an entity.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSightSoundSystem))]
public sealed class KsSightSoundTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string SoundFile = "/Audio/Effects/metal_scrape1.ogg";
    private const float Range = 8f;

    /// <summary>
    ///     Long enough that a stream still fading can't be mistaken for one that was cut.
    /// </summary>
    private const int LongFadeSeconds = 600;

    private const int SettleTicks = 5;

    private readonly EntProtoId _emitter = "KsTestSightSoundEmitter";
    private readonly EntProtoId _lingeringEmitter = "KsTestSightSoundLingeringEmitter";
    private readonly EntProtoId _wall = "KsTestSightSoundWall";
    private readonly EntProtoId _box = "KsTestSightSoundBox";

    [TestPrototypes]
    private static readonly string Prototypes = @$"
- type: entity
  id: KsTestSightSoundEmitter
  components:
  - type: Sprite
  - type: KsSightSound
    sound:
      path: {SoundFile}
    range: {Range}
    fadeOut: 0.1

- type: entity
  id: KsTestSightSoundLingeringEmitter
  parent: KsTestSightSoundEmitter
  components:
  - type: KsSightSound
    sound:
      path: {SoundFile}
    range: {Range}
    fadeOut: {LongFadeSeconds}

- type: entity
  id: KsTestSightSoundWall
  components:
  - type: Occluder

- type: entity
  id: KsTestSightSoundBox
  components:
  - type: ContainerContainer
    containers:
      box: !type:Container
        showContents: false
";

    private MapId _mapId;
    private EntityUid _viewerUid;

    private async Task SetUpViewer()
    {
        var testMap = await Pair.CreateTestMap();
        _mapId = testMap.MapId;

        await Server.WaitPost(() =>
        {
            _viewerUid = Server.EntMan.Spawn(null, At(0f));
            Server.EntMan.EnsureComponent<EyeComponent>(_viewerUid);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _viewerUid);
        });

        await Pair.RunTicksSync(SettleTicks);
    }

    private MapCoordinates At(float x) => new(new Vector2(x + 0.5f, 0.5f), _mapId);

    private async Task<EntityUid> Spawn(EntProtoId prototype, float x)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = Server.EntMan.Spawn(prototype, At(x)));
        await Pair.RunTicksSync(SettleTicks);
        return uid;
    }

    private async Task Delete(EntityUid uid)
    {
        await Server.WaitPost(() => Server.EntMan.DeleteEntity(uid));
        await Pair.RunTicksSync(SettleTicks);
    }

    /// <summary>
    ///     The client's live streams of the test sound.
    /// </summary>
    private async Task<List<(EntityUid Uid, bool Looped, bool Global, float Volume)>> Streams()
    {
        var streams = new List<(EntityUid, bool, bool, float)>();
        await Client.WaitPost(() =>
        {
            var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out var uid, out var audio))
            {
                if (audio.FileName == SoundFile && !CEntMan.IsQueuedForDeletion(uid))
                    streams.Add((uid, audio.Params.Loop, audio.Global, audio.Params.Volume));
            }
        });

        return streams;
    }

    private async Task AssertStreams(int count, string message)
    {
        var streams = await Streams();
        Assert.That(streams, Has.Count.EqualTo(count), message);
    }

    /// <summary>
    ///     That the one stream there was is still playing a second later, only quieter.
    /// </summary>
    private async Task AssertDyingAway(List<(EntityUid Uid, bool Looped, bool Global, float Volume)> before)
    {
        Assert.That(before, Has.Count.EqualTo(1), "in sight");

        await Pair.RunSeconds(1f);
        var fading = await Streams();
        Assert.That(fading, Has.Count.EqualTo(1), "still dying away");
        Assert.That(fading[0].Uid, Is.EqualTo(before[0].Uid), "the same stream");
        Assert.That(fading[0].Volume, Is.LessThan(before[0].Volume), "and quieter");
    }

    [Test]
    public async Task ASeenEntityIsHeardLoopedAndEverywhere()
    {
        await SetUpViewer();
        await AssertStreams(0, "nothing to see yet");

        await Spawn(_emitter, 4f);

        var streams = await Streams();
        Assert.That(streams, Has.Count.EqualTo(1), "an entity in sight is heard");
        Assert.That(streams[0].Looped, "the sound loops");
        Assert.That(streams[0].Global, "the sound is not positional");
    }

    [Test]
    public async Task TheSoundIsLeftOutOfAReplayRecording()
    {
        await SetUpViewer();

        var recorded = await KsReplayRecordingProbe.SoundsRecordedAsync(Pair, () =>
        {
            CEntMan.Spawn(_emitter, At(4f));
            Client.System<KsSightSoundSystem>().FrameUpdate(0f);
        });

        await AssertStreams(1, "the control: it did play");
        Assert.That(recorded, Is.Zero, "the looping sound went into the recording");
    }

    [Test]
    public async Task AWallStopsItAndItsRemovalStartsItAgain()
    {
        await SetUpViewer();
        await Spawn(_emitter, 4f);
        await AssertStreams(1, "in sight before the wall");

        var wallUid = await Spawn(_wall, 2f);
        await Pair.RunSeconds(0.5f);
        await AssertStreams(0, "a wall between them silences it");

        await Delete(wallUid);
        await AssertStreams(1, "heard again once the wall is gone");
    }

    [Test]
    public async Task AViewerBehindAWallHearsNothing()
    {
        await SetUpViewer();
        await Spawn(_wall, 2f);
        await Spawn(_emitter, 4f);

        await AssertStreams(0, "an entity behind a wall is not heard");
    }

    [Test]
    public async Task OutOfRangeIsSilent()
    {
        await SetUpViewer();
        var emitterUid = await Spawn(_emitter, Range + 2f);
        await AssertStreams(0, "out of range");

        await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetMapCoordinates(emitterUid, At(Range - 2f)));
        await Pair.RunTicksSync(SettleTicks);
        await AssertStreams(1, "the same entity is heard once in range");
    }

    [Test]
    public async Task TwoEntitiesShareOneStream()
    {
        await SetUpViewer();
        var firstUid = await Spawn(_emitter, 3f);
        var secondUid = await Spawn(_emitter, 4f);

        var streams = await Streams();
        Assert.That(streams, Has.Count.EqualTo(1), "two entities with one sound don't double it");

        await Delete(firstUid);
        await Pair.RunSeconds(0.5f);
        Assert.That(await Streams(), Is.EqualTo(streams), "the same stream goes on for the entity that is left");

        await Delete(secondUid);
        await Pair.RunSeconds(0.5f);
        await AssertStreams(0, "and stops with the last one");
    }

    [Test]
    public async Task DeletingTheEntityFadesTheSound()
    {
        await SetUpViewer();
        var emitterUid = await Spawn(_lingeringEmitter, 4f);
        var before = await Streams();

        await Delete(emitterUid);
        await AssertDyingAway(before);
    }

    [Test]
    public async Task RemovingTheComponentFadesTheSound()
    {
        await SetUpViewer();
        var emitterUid = await Spawn(_lingeringEmitter, 4f);
        var before = await Streams();

        await Client.WaitPost(() => CEntMan.RemoveComponent<KsSightSoundComponent>(ToClientUid(emitterUid)));
        await AssertDyingAway(before);
    }

    [Test]
    public async Task LeavingTheMapFadesTheSound()
    {
        await SetUpViewer();
        await Spawn(_lingeringEmitter, 4f);
        var before = await Streams();

        var otherMap = await Pair.CreateTestMap();
        await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetMapCoordinates(_viewerUid, new MapCoordinates(0.5f, 0.5f, otherMap.MapId)));
        await AssertDyingAway(before);
    }

    [Test]
    public async Task SeeingItAgainDuringTheFadeRestoresTheVolume()
    {
        await SetUpViewer();
        await Spawn(_lingeringEmitter, 4f);
        var before = await Streams();
        Assert.That(before, Has.Count.EqualTo(1), "in sight");

        var wallUid = await Spawn(_wall, 2f);
        await AssertDyingAway(before);

        await Delete(wallUid);
        Assert.That(await Streams(), Is.EqualTo(before), "the same stream, at full volume again");
    }

    [Test]
    public async Task LosingTheViewerCutsTheSound()
    {
        await SetUpViewer();
        await Spawn(_lingeringEmitter, 4f);
        await AssertStreams(1, "in sight");

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, null));
        await Pair.RunTicksSync(SettleTicks);
        await AssertStreams(0, "no viewer, nothing in sight");
    }

    [Test]
    public async Task AnInvisibleSpriteIsNotInSight()
    {
        await SetUpViewer();
        var emitterUid = await Spawn(_emitter, 4f);
        await AssertStreams(1, "in sight");

        await Client.WaitPost(() =>
        {
            var clientUid = ToClientUid(emitterUid);
            Client.System<SpriteSystem>().SetVisible((clientUid, CEntMan.GetComponent<SpriteComponent>(clientUid)), false);
        });
        await Pair.RunSeconds(0.5f);
        await AssertStreams(0, "an invisible entity is not heard");
    }

    [Test]
    public async Task AnEntityInAClosedContainerIsNotInSight()
    {
        await SetUpViewer();
        var boxUid = await Spawn(_box, 4f);
        var emitterUid = await Spawn(_emitter, 4f);
        await AssertStreams(1, "in sight");

        await Server.WaitAssertion(() =>
        {
            var containerSystem = Server.System<SharedContainerSystem>();
            Assert.That(containerSystem.Insert(emitterUid, containerSystem.GetContainer(boxUid, "box")));
        });
        await Pair.RunSeconds(0.5f);
        await AssertStreams(0, "an entity shut away is not heard");
    }
}
