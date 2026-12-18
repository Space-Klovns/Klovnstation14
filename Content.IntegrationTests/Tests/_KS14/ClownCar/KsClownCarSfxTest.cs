#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.Horn;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared.Jittering;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using NUnit.Framework;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car's sound fields resolve to existing assets, and crashes and driver movement play them with the rev
///         throttle.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarSfxTest : KsClownCarTestBase
{
    [Test]
    public async Task LiveCarSoundFieldsResolveToExistingAssets()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var resources = Server.ResolveDependency<IResourceManager>();
        await Server.WaitAssertion(() =>
        {
            var audio = SEntMan.System<SharedAudioSystem>();
            AssertLiveSoundFields(scene, audio, resources);
        });
    }

    private void AssertLiveSoundFields(Scene scene, SharedAudioSystem audio, IResourceManager resources)
    {
        var comp = scene.Comp;
        AssertSoundAssets(audio, resources, comp.RevEngineSound, nameof(comp.RevEngineSound));
        AssertSoundAssets(audio, resources, comp.ClickSound, nameof(comp.ClickSound));
        AssertSoundAssets(audio, resources, comp.ShoveSound, nameof(comp.ShoveSound));
        AssertSoundAssets(audio, resources, comp.HitHeavySound, nameof(comp.HitHeavySound));
        AssertSoundAssets(audio, resources, comp.CrashPinsSound, nameof(comp.CrashPinsSound));
        AssertSoundAssets(audio, resources, comp.CrashSound, nameof(comp.CrashSound));
        AssertSoundAssets(audio, resources, comp.RamSound, nameof(comp.RamSound));
        AssertSoundAssets(audio, resources, comp.ShatterSound, nameof(comp.ShatterSound));
        AssertSoundAssets(audio, resources, comp.SquishSound, nameof(comp.SquishSound));

        var horn = SEntMan.GetComponent<KsCrewVehicleHornComponent>(scene.Car);
        AssertSoundAssets(audio, resources, horn.Sound, nameof(horn.Sound));
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(scene.Car);
        AssertSoundAssets(audio, resources, runOver.HitSound, nameof(runOver.HitSound));
    }

    private void AssertSoundAssets(SharedAudioSystem audio, IResourceManager resources, SoundSpecifier? sound,
        string field)
    {
        var files = ConfiguredFiles(sound, field);
        var resolved = audio.GetAudioPath(audio.ResolveSound(sound!));
        Assert.That(resolved, Is.Not.Null.And.Not.Empty, $"{field} resolves to a playable path");
        Assert.That(resources.ContentFileExists(new ResPath(resolved!)), Is.True,
            $"{field} resolves to an existing asset");

        foreach (var file in files)
            Assert.That(resources.ContentFileExists(new ResPath(file)), Is.True, $"{field} asset {file} exists");
    }

    private string[] ConfiguredFiles(SoundSpecifier? sound, string field)
    {
        Assert.That(sound, Is.Not.Null, $"{field} is configured");
        var files = SoundFiles(sound!);
        Assert.That(files, Is.Not.Empty, $"{field} points at at least one file");
        return files;
    }

    private string[] SoundFiles(SoundSpecifier sound)
    {
        return sound switch
        {
            SoundPathSpecifier path => [path.Path.ToString()],
            SoundCollectionSpecifier { Collection: { } collection } =>
                SProtoMan.Index<SoundCollectionPrototype>(collection).PickFiles.Select(path => path.ToString()).ToArray(),
            _ => [],
        };
    }

    [Test]
    public async Task CrashPlaysConfiguredCrashAssets()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var comp = scene.Comp;
        var crashFiles = ConfiguredFiles(comp.CrashSound, nameof(comp.CrashSound));
        var pinsFiles = ConfiguredFiles(comp.CrashPinsSound, nameof(comp.CrashPinsSound));
        var heavyFiles = ConfiguredFiles(comp.HitHeavySound, nameof(comp.HitHeavySound));
        var shatterFiles = ConfiguredFiles(comp.ShatterSound, nameof(comp.ShatterSound));

        await Server.WaitPost(() =>
        {
            var crashed = new KsCrewVehicleCrashedEvent(EntityUid.Invalid, 0f, Vector2.Zero);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref crashed);
        });
        await Server.WaitAssertion(() =>
        {
            var clips = ServerAudioFiles(scene.Car);
            Assert.That(clips.Count(file => crashFiles.Contains(file)), Is.EqualTo(1),
                "the crash plays one of the configured crash sounds");
            Assert.That(pinsFiles.Any(file => clips.Contains(file)), Is.True,
                "the crash plays the configured crashpins sound");
            Assert.That(heavyFiles.Any(file => clips.Contains(file)), Is.True,
                "the crash plays the configured heavy hit sound");
            Assert.That(clips.Count(file => shatterFiles.Contains(file)), Is.EqualTo(1),
                "the crash plays one of the configured shatter sounds");
        });
    }

    [Test]
    public async Task MovingDriverRevPlaysAndRespectsCooldown()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var revFiles = ConfiguredFiles(scene.Comp.RevEngineSound, nameof(scene.Comp.RevEngineSound));

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerAudioFiles(scene.Car).Any(file => revFiles.Contains(file)), Is.False,
                "a parked driver does not rev the engine");
            Assert.That(scene.Comp.RevEngineNext, Is.EqualTo(TimeSpan.Zero), "precondition: the rev throttle is unused");
        });

        await SetCarMoveAsync(scene, true);
        await RunTicksSync(1);
        TimeSpan firstThrottle = default;
        await Server.WaitAssertion(() =>
        {
            firstThrottle = scene.Comp.RevEngineNext;
            var remaining = firstThrottle - SGameTiming.CurTime;
            var cooldown = scene.Comp.RevEngineCooldown;
            Assert.That(remaining, Is.GreaterThan(cooldown - SGameTiming.TickPeriod * 3),
                "moving sets RevEngineNext to now plus RevEngineCooldown");
            Assert.That(remaining, Is.LessThanOrEqualTo(cooldown));
            Assert.That(ServerAudioFiles(scene.Car).Any(file => revFiles.Contains(file)), Is.True,
                "a moving driver plays the configured rev engine sound");
        });

        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.RevEngineNext, Is.EqualTo(firstThrottle),
                "the cooldown blocks another rev on the next tick");
            Assert.That(ServerAudioFiles(scene.Car).Count(file => revFiles.Contains(file)), Is.EqualTo(1),
                "only one rev engine sound plays within the cooldown");
        });
        await SetCarMoveAsync(scene, false);
    }

    [Test]
    public async Task MovingDriverWobblesCarWithConfiguredJitter()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<JitteringComponent>(scene.Car), Is.False,
                "a parked car does not wobble"));

        await SetCarMoveAsync(scene, true);
        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<JitteringComponent>(scene.Car), Is.True,
                "a moving driver gives the car a playful wobble");
            var jitter = SEntMan.GetComponent<JitteringComponent>(scene.Car);
            Assert.That(jitter.Amplitude, Is.EqualTo(scene.Comp.MoveWobbleAmplitude).Within(0.001f),
                "the wobble amplitude comes from the car's MoveWobbleAmplitude");
            Assert.That(jitter.Frequency, Is.EqualTo(scene.Comp.MoveWobbleFrequency).Within(0.001f),
                "the wobble frequency comes from the car's MoveWobbleFrequency");
        });
        await SetCarMoveAsync(scene, false);
    }

    private async Task SetCarMoveAsync(Scene scene, bool moving)
    {
        await Server.WaitPost(() =>
        {
            var mover = new Entity<InputMoverComponent>(scene.Car, SEntMan.GetComponent<InputMoverComponent>(scene.Car));
            SEntMan.System<SharedMoverController>().SetVelocityDirection(mover, Direction.North, subTick: 0, enabled: moving);
        });
    }
}
