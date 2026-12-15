#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared._KS14.Random.Helpers;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Audio.ContinuousSound;

/// <summary>
///     What a client plays for a continuous sound the server turns on and off: the start, loop and end clips in
///         order, and the right part of the sequence for a client that sees the emitter late.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedContinuousSoundSystem))]
public sealed class KsContinuousSoundPlaybackTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string StartFile = "/Audio/Machines/door_lock_on.ogg";
    private const string LoopFile = "/Audio/Effects/metal_scrape1.ogg";
    private const string EndFile = "/Audio/Machines/door_lock_off.ogg";

    private readonly ProtoId<KsContinuousSoundPrototype> _sound = "KsTestContinuousPlayback";
    private readonly ProtoId<KsContinuousSoundPrototype> _fadingSound = "KsTestContinuousPlaybackFading";
    private readonly ProtoId<KsContinuousSoundPrototype> _finishSound = "KsTestContinuousPlaybackFinish";
    private readonly ProtoId<KsContinuousSoundPrototype> _fadingEndSound = "KsTestContinuousPlaybackEndCuts";
    private readonly ProtoId<KsContinuousSoundPrototype> _collectionSound = "KsTestContinuousPlaybackCollection";
    private readonly EntProtoId _emitter = "KsTestContinuousEmitter";
    private readonly ProtoId<SoundCollectionPrototype> _vendingDispense = "KsVendingDispense";

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksContinuousSound
  id: KsTestContinuousPlayback
  start:
    path: /Audio/Machines/door_lock_on.ogg
  loop:
    path: /Audio/Effects/metal_scrape1.ogg
  end:
    path: /Audio/Machines/door_lock_off.ogg

- type: ksContinuousSound
  id: KsTestContinuousPlaybackFading
  loop:
    path: /Audio/Effects/metal_scrape1.ogg
  fadeIn: 0.5
  fadeOut: 0.5

- type: ksContinuousSound
  id: KsTestContinuousPlaybackFinish
  start:
    path: /Audio/Machines/door_lock_on.ogg
  loop:
    path: /Audio/Effects/metal_scrape1.ogg
  end:
    path: /Audio/Machines/door_lock_off.ogg
  stopDuringStart: Finish

- type: ksContinuousSound
  id: KsTestContinuousPlaybackEndCuts
  loop:
    path: /Audio/Effects/metal_scrape1.ogg
  end:
    path: /Audio/Machines/door_lock_off.ogg
  endCutsLoop: false
  fadeOut: 0.5

- type: ksContinuousSound
  id: KsTestContinuousPlaybackCollection
  loop:
    collection: KsVendingDispense

- type: entity
  id: KsTestContinuousEmitter
  components:
  - type: KsContinuousSound
";

    /// <summary>
    ///     The files the client is playing for an emitter, as (file, looped) pairs.
    /// </summary>
    private List<(string File, bool Looped)> ClientClips(EntityUid serverEmitterUid)
    {
        var clips = new List<(string, bool)>();
        var clientUid = ToClientUid(serverEmitterUid);
        var childEnumerator = CEntMan.GetComponent<TransformComponent>(clientUid).ChildEnumerator;
        while (childEnumerator.MoveNext(out var childUid))
        {
            if (!CEntMan.TryGetComponent<AudioComponent>(childUid, out var audioComponent)
                || CEntMan.IsQueuedForDeletion(childUid)
                || CEntMan.GetComponent<MetaDataComponent>(childUid).EntityLifeStage >= EntityLifeStage.Terminating)
                continue;

            clips.Add((audioComponent.FileName, audioComponent.Params.Loop));
        }

        return clips;
    }

    private int SecondsToTicks(TimeSpan time) => (int)Math.Ceiling(time.TotalSeconds * SGameTiming.TickRate);

    private async Task<TimeSpan> ClipLength(string file)
    {
        var length = TimeSpan.Zero;
        await Client.WaitPost(() => length = Client.System<SharedAudioSystem>().GetAudioLength(new ResolvedPathSpecifier(file)));
        return length;
    }

    [Test]
    public async Task TestStartLoopAndEndPlayInOrder()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();
        var startLength = await ClipLength(StartFile);

        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _sound, true);
        });

        await Pair.RunTicksSync(3);
        var ticksSoFar = 3;

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (StartFile, false) }),
                "turning on plays the start clip, and only that");
        });

        // Until the loop comes in, bounded well past when it should.
        var loopStarted = false;
        for (; ticksSoFar < SecondsToTicks(startLength * 3) && !loopStarted; ticksSoFar++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => loopStarted = ClientClips(emitterUid).Contains((LoopFile, true)));
        }

        Assert.That(loopStarted, "the loop follows the start clip");
        Assert.That(ticksSoFar, Is.GreaterThanOrEqualTo(SecondsToTicks(startLength) - 2),
            "and not before the start clip has played");

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _sound, false));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var clips = ClientClips(emitterUid);
            Assert.That(clips, Does.Contain((EndFile, false)), "turning off plays the end clip");
            Assert.That(clips, Does.Not.Contain((LoopFile, true)), "and the loop stops");
        });
    }

    [Test]
    public async Task TestAClientSeeingTheEmitterLateJoinsTheLoopAndHearsNoOldEnd()
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);

        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var transformSystem = Server.System<SharedTransformSystem>();
        var testMap = await Pair.CreateTestMap();
        var farAway = new Vector2(1000f, 1000f);

        var loopingUid = EntityUid.Invalid;
        var stoppedUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var viewerUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            Server.EntMan.EnsureComponent<EyeComponent>(viewerUid);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);

            loopingUid = Server.EntMan.SpawnEntity(null, new MapCoordinates(farAway, testMap.MapId));
            stoppedUid = Server.EntMan.SpawnEntity(null, new MapCoordinates(farAway + Vector2.One, testMap.MapId));
            continuousSoundSystem.SetActive(loopingUid, _sound, true);
            continuousSoundSystem.SetActive(stoppedUid, _sound, true);
        });

        await Pair.RunTicksSync(2);
        await Server.WaitPost(() => continuousSoundSystem.SetActive(stoppedUid, _sound, false));

        // Past the start clip of the one, and the end clip of the other.
        var wait = await ClipLength(StartFile) + await ClipLength(EndFile) + TimeSpan.FromSeconds(1);
        await Pair.RunTicksSync(SecondsToTicks(wait));

        var loopingNetEntity = Server.EntMan.GetNetEntity(loopingUid);
        var stoppedNetEntity = Server.EntMan.GetNetEntity(stoppedUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(loopingNetEntity, out _), Is.False,
                "pvs has to keep the emitters from the client until they come near, or this tests nothing");
            Assert.That(CEntMan.TryGetEntity(stoppedNetEntity, out _), Is.False);
        });

        await Server.WaitPost(() =>
        {
            transformSystem.SetCoordinates(loopingUid, testMap.GridCoords.Offset(new Vector2(1f, 0f)));
            transformSystem.SetCoordinates(stoppedUid, testMap.GridCoords.Offset(new Vector2(2f, 0f)));
        });

        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(loopingNetEntity, out _), "the emitters reach the client once near");
            Assert.That(ClientClips(loopingUid), Is.EquivalentTo(new[] { (LoopFile, true) }),
                "a sound that began long ago is joined at its loop, never its start");
            Assert.That(ClientClips(stoppedUid), Is.Empty,
                "and one that stopped long ago makes no sound at all: no old end clip");
        });
    }

    /// <summary>
    ///     The volume of the one clip the client is playing for an emitter.
    /// </summary>
    private float ClientLoopVolume(EntityUid serverEmitterUid)
    {
        var childEnumerator = CEntMan.GetComponent<TransformComponent>(ToClientUid(serverEmitterUid)).ChildEnumerator;
        while (childEnumerator.MoveNext(out var childUid))
        {
            if (CEntMan.TryGetComponent<AudioComponent>(childUid, out var audioComponent) && !CEntMan.IsQueuedForDeletion(childUid))
                return audioComponent.Params.Volume;
        }

        Assert.Fail("the emitter is playing nothing");
        return 0f;
    }

    [Test]
    public async Task TestTheLoopFadesInAndOut()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();
        var fadingSound = SProtoMan.Index(_fadingSound);

        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _fadingSound, true);
        });

        await Pair.RunTicksSync(3);
        var fullVolume = fadingSound.Params.Volume;
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (LoopFile, true) }));
            Assert.That(ClientLoopVolume(emitterUid), Is.LessThan(fullVolume - 1f), "the loop starts quiet");
        });

        await Pair.RunTicksSync(SecondsToTicks(fadingSound.FadeIn) + 2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientLoopVolume(emitterUid), Is.EqualTo(fullVolume).Within(0.01f), "and is at full volume once faded in");
        });

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _fadingSound, false));
        await Pair.RunTicksSync(SecondsToTicks(fadingSound.FadeOut / 2));
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (LoopFile, true) }), "turning off fades the loop rather than cutting it");
            Assert.That(ClientLoopVolume(emitterUid), Is.LessThan(fullVolume - 1f), "so it is quieter half way through");
        });

        await Pair.RunTicksSync(SecondsToTicks(fadingSound.FadeOut) + 2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.Empty, "and gone once faded out");
        });
    }

    [Test]
    public async Task TestTurningOffAndOnBeforeTheFadeEndsCancelsTheOldFade()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();
        var fadingSound = SProtoMan.Index(_fadingSound);

        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _fadingSound, true);
        });

        await Pair.RunTicksSync(SecondsToTicks(fadingSound.FadeIn) + 3);

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _fadingSound, false));
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (LoopFile, true) }), "setup: the old loop is fading");
        });

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _fadingSound, true));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (LoopFile, true) }),
                "turning back on cancels the old fading loop instead of layering a second copy");
        });
    }

    [Test]
    public async Task TestLoopFadesUnderEndAndRestartingCancelsBoth()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();

        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _fadingEndSound, true);
        });
        await Pair.RunTicksSync(4);

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _fadingEndSound, false));
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            var clips = ClientClips(emitterUid);
            Assert.That(clips, Does.Contain((EndFile, false)), "endCutsLoop false plays the end clip");
            Assert.That(clips, Does.Contain((LoopFile, true)), "while the loop fades underneath it");
        });

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _fadingEndSound, true));
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (LoopFile, true) }),
                "turning on again stops the end and cancels the fading loop");
        });
    }

    [Test]
    public async Task TestStopDuringStartFinishLetsStartPlayOutThenPlaysEnd()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();
        var startLength = await ClipLength(StartFile);

        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _finishSound, true);
        });
        await Pair.RunTicksSync(4);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (StartFile, false) }), "setup: start clip playing");
        });

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _finishSound, false));
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            var clips = ClientClips(emitterUid);
            Assert.That(clips, Is.EquivalentTo(new[] { (StartFile, false) }),
                "Finish lets the start clip play out and does not start the loop or end yet");
        });

        // The start clip's audio entity outlives its playback by the engine's despawn buffer, so wait for it to despawn
        // while checking that the loop never starts.
        var loopStarted = false;
        var startGone = false;
        for (var i = 0; i < SecondsToTicks(startLength + TimeSpan.FromSeconds(1.5)) && !startGone; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                var clips = ClientClips(emitterUid);
                loopStarted |= clips.Contains((LoopFile, true));
                startGone = !clips.Contains((StartFile, false));
            });
        }

        Assert.That(loopStarted, Is.False, "Finish never starts the loop");
        Assert.That(startGone, Is.True, "the start clip rings out");
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (EndFile, false) }),
                "and the end clip follows the finished start clip");
        });
    }

    [Test]
    public async Task TestStopAllPlaysEndClipsAndStopsFadingLoops()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();
        var fadingSound = SProtoMan.Index(_fadingSound);
        var endLength = await ClipLength(EndFile);

        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _sound, true);
            continuousSoundSystem.SetActive(emitterUid, _fadingSound, true);
        });
        await Pair.RunTicksSync(4);
        await Server.WaitPost(() => continuousSoundSystem.StopAll(emitterUid));
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            var clips = ClientClips(emitterUid);
            Assert.That(clips, Does.Contain((EndFile, false)), "StopAll plays the end clip of a stopped sound");
            Assert.That(clips, Does.Not.Contain((StartFile, false)), "and does not leave the start clip running");
        });

        var wait = (fadingSound.FadeOut > endLength ? fadingSound.FadeOut : endLength) + TimeSpan.FromSeconds(1);
        await Pair.RunTicksSync(SecondsToTicks(wait));
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.Empty, "everything StopAll stopped is gone once its end or fade finishes");
        });
    }

    [Test]
    public async Task TestTheClientPicksTheSharedStableCollectionFile()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var testMap = await Pair.CreateTestMap();
        var emitterUid = EntityUid.Invalid;
        var expected = string.Empty;

        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords);
            continuousSoundSystem.SetActive(emitterUid, _collectionSound, true);

            var since = SComp<KsContinuousSoundComponent>(emitterUid).ActiveSince[_collectionSound];
            var netId = KsSharedRandomExtensions.GetNetId(emitterUid, Server.EntMan);
            var collection = SProtoMan.Index(_vendingDispense);
            var index = KsContinuousSoundPlanner.PickIndex(collection.PickFiles.Count, netId, since, _collectionSound.Id, 1);
            expected = collection.PickFiles[index].ToString();
        });

        await Pair.RunTicksSync(4);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (expected, true) }),
                "the client picks the same deterministic collection file as the planner says");
        });
    }

    [Test]
    public async Task TestRefusedPredictedStartStopsSilentlyWithoutAnEndClip()
    {
        var serverCommand = Server.System<KsTestContinuousSoundCommandSystem>();
        var testMap = await Pair.CreateTestMap();

        var emitterUid = EntityUid.Invalid;
        var netEmitter = NetEntity.Invalid;
        await Server.WaitPost(() =>
        {
            emitterUid = Server.EntMan.SpawnEntity(_emitter, testMap.MapCoords);
            netEmitter = Server.EntMan.GetNetEntity(emitterUid);
            serverCommand.Accept = false;
        });
        await Pair.RunTicksSync(5);

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new KsTestContinuousSoundSetMessage(netEmitter, _sound.Id, true)));
        await Client.WaitRunTicks(2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientClips(emitterUid), Is.EquivalentTo(new[] { (StartFile, false) }), "the prediction plays the start clip");
        });

        // The server never accepted the start; its empty state arrives and rolls the prediction back.
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var clips = ClientClips(emitterUid);
            Assert.That(clips, Is.Empty, "a refused prediction stops silently");
            Assert.That(clips, Does.Not.Contain((EndFile, false)), "and plays no end clip");
        });
    }
}

public sealed partial class KsTestContinuousSoundCommandSystem : EntitySystem
{
    [Dependency] private KsSharedContinuousSoundSystem _continuousSoundSystem = default!;

    public bool Accept = true;

    public override void Initialize()
    {
        SubscribeAllEvent<KsTestContinuousSoundSetMessage>(OnSet);
    }

    private void OnSet(KsTestContinuousSoundSetMessage message, EntitySessionEventArgs args)
    {
        if (!Accept)
            return;

        _continuousSoundSystem.SetActive(GetEntity(message.Uid), message.Sound, message.Active);
    }
}

[Serializable, NetSerializable]
public sealed class KsTestContinuousSoundSetMessage : EntityEventArgs
{
    public KsTestContinuousSoundSetMessage(NetEntity uid, string sound, bool active)
    {
        Uid = uid;
        Sound = sound;
        Active = active;
    }

    public NetEntity Uid { get; }
    public string Sound { get; }
    public bool Active { get; }
}
