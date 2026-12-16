#nullable enable
using System;
using System.Collections.Generic;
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
///     The clown car's Goon and TG sound mapping: every live field resolves to an existing asset, and crashes and
///         driver movement play them with the rev throttle.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarSfxTest : KsClownCarTestBase
{
    private const string VehicleDir = "/Audio/_KS14/Vehicles/ClownCar/";
    private const string ClickFile = "/Audio/_KS14/Effects/click.ogg";

    private static readonly string[] ExpectedAssets =
    [
        VehicleDir + "rev_engine.ogg",
        VehicleDir + "generic_shove.ogg",
        VehicleDir + "generic_hit_heavy.ogg",
        VehicleDir + "carhorn.ogg",
        VehicleDir + "crash1.ogg",
        VehicleDir + "crash2.ogg",
        VehicleDir + "crashpins.ogg",
        VehicleDir + "ram1.ogg",
        VehicleDir + "ram2.ogg",
        VehicleDir + "ram3.ogg",
        VehicleDir + "glass_shatter_1.ogg",
        VehicleDir + "glass_shatter_2.ogg",
        VehicleDir + "glass_shatter_3.ogg",
        VehicleDir + "cartoon_splat.ogg",
        ClickFile,
    ];

    private static readonly string[] CrashFiles = [VehicleDir + "crash1.ogg", VehicleDir + "crash2.ogg"];
    private static readonly string[] ShatterFiles =
    [
        VehicleDir + "glass_shatter_1.ogg",
        VehicleDir + "glass_shatter_2.ogg",
        VehicleDir + "glass_shatter_3.ogg",
    ];

    [Test]
    public async Task LiveCarWiresEveryGoonAndTgSoundAsset()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var resources = Server.ResolveDependency<IResourceManager>();
        await Server.WaitAssertion(() =>
        {
            var audio = SEntMan.System<SharedAudioSystem>();
            var referenced = new HashSet<string>();
            AssertLiveSoundFields(scene, audio, resources, referenced);
            Assert.That(referenced, Is.EquivalentTo(ExpectedAssets),
                "every Goon/TG clown car sound asset is wired into the live car");
        });
    }

    private void AssertLiveSoundFields(Scene scene, SharedAudioSystem audio, IResourceManager resources,
        HashSet<string> referenced)
    {
        var comp = scene.Comp;
        AssertSoundAssets(audio, resources, comp.RevEngineSound, referenced, VehicleDir + "rev_engine.ogg");
        AssertSoundAssets(audio, resources, comp.ClickSound, referenced, ClickFile);
        AssertSoundAssets(audio, resources, comp.ShoveSound, referenced, VehicleDir + "generic_shove.ogg");
        AssertSoundAssets(audio, resources, comp.HitHeavySound, referenced, VehicleDir + "generic_hit_heavy.ogg");
        AssertSoundAssets(audio, resources, comp.CrashPinsSound, referenced, VehicleDir + "crashpins.ogg");
        AssertSoundAssets(audio, resources, comp.CrashSound, referenced, CrashFiles);
        AssertSoundAssets(audio, resources, comp.RamSound, referenced,
            VehicleDir + "ram1.ogg", VehicleDir + "ram2.ogg", VehicleDir + "ram3.ogg");
        AssertSoundAssets(audio, resources, comp.ShatterSound, referenced, ShatterFiles);
        AssertSoundAssets(audio, resources, comp.SquishSound, referenced, VehicleDir + "cartoon_splat.ogg");

        var horn = SEntMan.GetComponent<KsCrewVehicleHornComponent>(scene.Car);
        AssertSoundAssets(audio, resources, horn.Sound, referenced, VehicleDir + "carhorn.ogg");
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(scene.Car);
        AssertSoundAssets(audio, resources, runOver.HitSound, referenced, VehicleDir + "generic_hit_heavy.ogg");
    }

    private void AssertSoundAssets(SharedAudioSystem audio, IResourceManager resources, SoundSpecifier? sound,
        HashSet<string> referenced, params string[] expectedFiles)
    {
        Assert.That(sound, Is.Not.Null, $"the sound field for {string.Join(", ", expectedFiles)} is configured");
        var files = SoundFiles(sound!);
        Assert.That(files, Is.EquivalentTo(expectedFiles), "the sound specifier points at the expected asset(s)");

        var resolved = audio.GetAudioPath(audio.ResolveSound(sound!));
        Assert.That(resolved, Is.Not.Null.And.Not.Empty, "the sound specifier resolves to a playable path");
        Assert.That(resources.ContentFileExists(new ResPath(resolved!)), Is.True, $"resolved asset {resolved} exists");

        foreach (var file in files)
        {
            Assert.That(resources.ContentFileExists(new ResPath(file)), Is.True, $"asset {file} exists");
            referenced.Add(file);
        }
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
    public async Task CrashPlaysGoonAndTgCrashAssets()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);

        await Server.WaitPost(() =>
        {
            var crashed = new KsCrewVehicleCrashedEvent(EntityUid.Invalid, 0f, Vector2.Zero);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref crashed);
        });
        await Server.WaitAssertion(() =>
        {
            var clips = ServerAudioFiles(scene.Car);
            Assert.That(clips.Count(file => CrashFiles.Contains(file)), Is.EqualTo(1),
                "the crash plays one of the TG crash sounds");
            Assert.That(clips, Does.Contain(VehicleDir + "crashpins.ogg"), "the crash plays crashpins");
            Assert.That(clips, Does.Contain(VehicleDir + "generic_hit_heavy.ogg"), "the crash plays the Goon heavy hit");
            Assert.That(clips.Count(file => ShatterFiles.Contains(file)), Is.EqualTo(1),
                "the crash plays one of the Goon glass shatters");
        });
    }

    [Test]
    public async Task MovingDriverRevPlaysAndRespectsCooldown()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var revFile = VehicleDir + "rev_engine.ogg";

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerAudioFiles(scene.Car), Does.Not.Contain(revFile), "a parked driver does not rev the engine");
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
            Assert.That(ServerAudioFiles(scene.Car), Does.Contain(revFile),
                "a moving driver plays the rev engine sound");
        });

        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.RevEngineNext, Is.EqualTo(firstThrottle),
                "the cooldown blocks another rev on the next tick");
            Assert.That(ServerAudioFiles(scene.Car).Count(file => file == revFile), Is.EqualTo(1),
                "only one rev engine sound plays within the cooldown");
        });
        await SetCarMoveAsync(scene, false);
    }

    [Test]
    public async Task LiveCarRevEngineCooldownIsOneSecond()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
            Assert.That(scene.Comp.RevEngineCooldown, Is.EqualTo(TimeSpan.FromSeconds(1)),
                "the live car's rev engine cooldown is 1 second"));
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
