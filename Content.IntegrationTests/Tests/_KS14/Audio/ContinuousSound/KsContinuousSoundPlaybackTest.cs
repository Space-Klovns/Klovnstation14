#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Audio.ContinuousSound;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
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
}
