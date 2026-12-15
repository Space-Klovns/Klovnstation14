#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Audio.ContinuousSound;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Audio.ContinuousSound;

/// <summary>
///     The networked state behind continuous sounds, on the server alone: what turning a sound on and off records,
///         and that it survives pausing, saving and loading.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedContinuousSoundSystem))]
public sealed class KsContinuousSoundStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly ProtoId<KsContinuousSoundPrototype> _fullSound = "KsTestContinuousStateFull";
    private readonly ProtoId<KsContinuousSoundPrototype> _loopSound = "KsTestContinuousStateLoop";

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksContinuousSound
  id: KsTestContinuousStateFull
  start:
    path: /Audio/Machines/door_lock_on.ogg
  loop:
    path: /Audio/Effects/metal_scrape1.ogg
  end:
    path: /Audio/Machines/door_lock_off.ogg

- type: ksContinuousSound
  id: KsTestContinuousStateLoop
  loop:
    path: /Audio/Effects/metal_scrape1.ogg
";

    private async Task<EntityUid> SpawnEmitterAsync()
    {
        var testMap = await Pair.CreateTestMap();
        var emitterUid = EntityUid.Invalid;
        await Server.WaitPost(() => emitterUid = Server.EntMan.SpawnEntity(null, testMap.MapCoords));
        return emitterUid;
    }

    [Test]
    public async Task TestSetActiveRecordsAndIsIdempotent()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var emitterUid = await SpawnEmitterAsync();

        var turnedOnAt = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.EntMan.HasComponent<KsContinuousSoundComponent>(emitterUid), Is.False);

            continuousSoundSystem.SetActive(emitterUid, _fullSound, true);
            turnedOnAt = SGameTiming.CurTime;

            var component = Server.EntMan.GetComponent<KsContinuousSoundComponent>(emitterUid);
            Assert.That(component.ActiveSince[_fullSound], Is.EqualTo(turnedOnAt), "turning on adds the component and records when");
            Assert.That(continuousSoundSystem.IsActive(emitterUid, _fullSound));
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var component = Server.EntMan.GetComponent<KsContinuousSoundComponent>(emitterUid);
            var modifiedTick = component.LastModifiedTick;

            continuousSoundSystem.SetActive(emitterUid, _fullSound, true);

            Assert.That(component.ActiveSince[_fullSound], Is.EqualTo(turnedOnAt), "turning on a sound that is on keeps when it began");
            Assert.That(component.LastModifiedTick, Is.EqualTo(modifiedTick), "and dirties nothing");

            continuousSoundSystem.SetActive(emitterUid, _fullSound, false);
            Assert.That(component.ActiveSince, Does.Not.ContainKey(_fullSound));
            Assert.That(component.StoppedAt[_fullSound], Is.EqualTo(SGameTiming.CurTime), "turning off records when");
            Assert.That(continuousSoundSystem.IsActive(emitterUid, _fullSound), Is.False);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var component = Server.EntMan.GetComponent<KsContinuousSoundComponent>(emitterUid);
            var modifiedTick = component.LastModifiedTick;
            var stoppedAt = component.StoppedAt[_fullSound];

            continuousSoundSystem.SetActive(emitterUid, _fullSound, false);
            Assert.That(component.StoppedAt[_fullSound], Is.EqualTo(stoppedAt), "turning off a sound that is off keeps when it stopped");
            Assert.That(component.LastModifiedTick, Is.EqualTo(modifiedTick), "and dirties nothing");

            continuousSoundSystem.SetActive(emitterUid, _fullSound, true);
            Assert.That(component.StoppedAt, Does.Not.ContainKey(_fullSound), "turning on again drops the stop record");
            Assert.That(component.ActiveSince[_fullSound], Is.EqualTo(SGameTiming.CurTime), "and starts afresh");
        });
    }

    [Test]
    public async Task TestEveryContinuousSoundHasAClip()
    {
        var clips = new List<(string Sound, ResPath Path)>();
        await Server.WaitAssertion(() =>
        {
            foreach (var prototype in SProtoMan.EnumeratePrototypes<KsContinuousSoundPrototype>())
            {
                var hasClip = false;
                foreach (var sound in new[] { prototype.Start, prototype.Loop, prototype.End })
                {
                    if (sound == null)
                        continue;

                    hasClip = true;
                    switch (sound)
                    {
                        case SoundPathSpecifier path:
                            clips.Add((prototype.ID, path.Path));
                            break;
                        case SoundCollectionSpecifier { Collection: { } collectionId }:
                            foreach (var path in SProtoMan.Index<SoundCollectionPrototype>(collectionId).PickFiles)
                                clips.Add((prototype.ID, path));
                            break;
                        default:
                            Assert.Fail($"{prototype.ID} has an unsupported clip specifier");
                            break;
                    }
                }

                Assert.That(hasClip, Is.True, $"{prototype.ID} has no start, loop or end clip, so it never makes a sound");
            }
        });

        Assert.That(clips, Is.Not.Empty, "no continuous sound prototypes were found");
        await Client.WaitAssertion(() =>
        {
            var cache = Client.ResolveDependency<IResourceCache>();
            foreach (var (sound, path) in clips)
            {
                Assert.That(cache.ContentFileExists(path), $"{sound}: clip {path} does not exist");
                var resource = cache.GetResource<AudioResource>(path);
                Assert.That(resource.AudioStream.Length, Is.GreaterThan(TimeSpan.Zero), $"{sound}: clip {path} is empty");
                Assert.That(resource.AudioStream.ChannelCount, Is.EqualTo(1),
                    $"{sound}: clip {path} must be mono so positional emitters play at the right volume");
            }
        });
    }

    [Test]
    public async Task TestStoppedRecordsArePrunedWhileIdle()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var serverContinuousSoundSystem = Server.System<Content.Server._KS14.Audio.ContinuousSound.KsContinuousSoundSystem>();
        var emitterUid = await SpawnEmitterAsync();

        await Server.WaitAssertion(() =>
        {
            continuousSoundSystem.SetActive(emitterUid, _fullSound, true);
            continuousSoundSystem.SetActive(emitterUid, _fullSound, false);

            var component = Server.EntMan.GetComponent<KsContinuousSoundComponent>(emitterUid);
            Assert.That(component.StoppedAt, Does.ContainKey(_fullSound), "setup: turning off records when it stopped");

            serverContinuousSoundSystem.PruneExpiredStopped(SGameTiming.CurTime);
            Assert.That(component.StoppedAt, Does.ContainKey(_fullSound), "a recent stop record is kept");

            serverContinuousSoundSystem.PruneExpiredStopped(SGameTiming.CurTime + KsSharedContinuousSoundSystem.StoppedRecordLifetime + TimeSpan.FromSeconds(1));
            Assert.That(component.StoppedAt, Does.Not.ContainKey(_fullSound), "an old stop record is pruned while the emitter is idle");
        });

        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var component = CEntMan.GetComponent<KsContinuousSoundComponent>(ToClientUid(emitterUid));
            Assert.That(component.StoppedAt, Does.Not.ContainKey(_fullSound), "and clients are told the old stop record is gone");
        });
    }

    [Test]
    public async Task TestStopAllStopsEverySoundAndKeepsTheComponent()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var emitterUid = await SpawnEmitterAsync();

        await Server.WaitAssertion(() =>
        {
            continuousSoundSystem.SetActive(emitterUid, _fullSound, true);
            continuousSoundSystem.SetActive(emitterUid, _loopSound, true);
            continuousSoundSystem.StopAll(emitterUid);

            Assert.That(Server.EntMan.TryGetComponent<KsContinuousSoundComponent>(emitterUid, out var component),
                "the component stays when every sound is off");
            Assert.That(component!.ActiveSince, Is.Empty);
            Assert.That(component.StoppedAt.Keys, Is.EquivalentTo(new[] { _fullSound, _loopSound }));
        });
    }

    [Test]
    public async Task TestPausingShiftsWhenTheSoundBegan()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var metaDataSystem = Server.System<MetaDataSystem>();
        var emitterUid = await SpawnEmitterAsync();

        var turnedOnAt = TimeSpan.Zero;
        var pausedAt = TimeSpan.Zero;
        await Server.WaitPost(() =>
        {
            continuousSoundSystem.SetActive(emitterUid, _fullSound, true);
            turnedOnAt = SGameTiming.CurTime;
            metaDataSystem.SetEntityPaused(emitterUid, true);
            pausedAt = SGameTiming.CurTime;
        });

        await Pair.RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            metaDataSystem.SetEntityPaused(emitterUid, false);
            var pausedFor = SGameTiming.CurTime - pausedAt;
            Assert.That(pausedFor, Is.GreaterThan(TimeSpan.Zero));

            var component = Server.EntMan.GetComponent<KsContinuousSoundComponent>(emitterUid);
            Assert.That(component.ActiveSince[_fullSound], Is.EqualTo(turnedOnAt + pausedFor),
                "time spent paused doesn't count towards how far into the sound the entity is");
        });
    }

    [Test]
    public async Task TestSaveAndLoadKeepsTheSoundOnAndHowLongAgoItBegan()
    {
        var continuousSoundSystem = Server.System<KsSharedContinuousSoundSystem>();
        var mapLoaderSystem = Server.System<MapLoaderSystem>();
        var emitterUid = await SpawnEmitterAsync();

        await Server.WaitPost(() => continuousSoundSystem.SetActive(emitterUid, _fullSound, true));
        await Pair.RunTicksSync(30);

        var saved = string.Empty;
        var elapsedAtSave = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            elapsedAtSave = SGameTiming.CurTime - Server.EntMan.GetComponent<KsContinuousSoundComponent>(emitterUid).ActiveSince[_fullSound];
            Assert.That(elapsedAtSave, Is.GreaterThan(TimeSpan.Zero));

            using var writer = new StringWriter();
            Assert.That(mapLoaderSystem.TrySaveEntity(emitterUid, writer));
            saved = writer.ToString();
        });

        // Later, so a save holding absolute times would read back wrong.
        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            using var reader = new StringReader(saved);
            Assert.That(mapLoaderSystem.TryLoadEntity(reader, "continuous sound save", out var loaded));

            Assert.That(Server.EntMan.TryGetComponent<KsContinuousSoundComponent>(loaded!.Value, out var component),
                "the component is saved");
            Assert.That(component!.ActiveSince, Does.ContainKey(_fullSound), "with the sound still on");
            Assert.That(SGameTiming.CurTime - component.ActiveSince[_fullSound], Is.EqualTo(elapsedAtSave),
                "and as far into it as when it was saved, not wherever the old absolute time lands now");

            Server.EntMan.DeleteEntity(loaded.Value);
        });
    }
}
