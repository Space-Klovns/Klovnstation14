#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     What the connected client sees of the clown car: the continuous engine loop while a driver is present, and
///         predicted passenger resistance agreeing with the server.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarConnectedTest : KsClownCarConnectedTestBase
{
    private sealed record AudioScene(EntityUid Car, EntityUid Driver, EntityUid Passenger, EntityUid NextDriver, string EngineFile);

    private List<(string File, bool Looped)> ClientClips(EntityUid serverEmitter)
    {
        var clips = new List<(string, bool)>();
        var clientUid = ToClient(serverEmitter);
        var childEnumerator = CEntMan.GetComponent<TransformComponent>(clientUid).ChildEnumerator;
        while (childEnumerator.MoveNext(out var childUid))
        {
            if (!CEntMan.TryGetComponent<AudioComponent>(childUid, out var audioComponent) ||
                CEntMan.IsQueuedForDeletion(childUid) ||
                CEntMan.GetComponent<MetaDataComponent>(childUid).EntityLifeStage >= EntityLifeStage.Terminating)
            {
                continue;
            }

            clips.Add((audioComponent.FileName, audioComponent.Params.Loop));
        }

        return clips;
    }

    private async Task<AudioScene> SpawnAudioSceneAsync()
    {
        EntityUid car = default;
        EntityUid driver = default;
        EntityUid passenger = default;
        EntityUid nextDriver = default;
        var engineFile = string.Empty;
        await Server.WaitPost(() =>
        {
            car = SEntMan.SpawnEntity(Car, Origin.Offset(new Vector2(1.5f, 0f)));
            driver = SpawnMob(Origin.Offset(new Vector2(0f, 0f)));
            passenger = SpawnMob(Origin.Offset(new Vector2(1f, 0f)));
            nextDriver = SpawnMob(Origin.Offset(new Vector2(2f, 0f)));

            var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            var prototype = ProtoMan.Index(comp.EngineSound);
            Assert.That(prototype.Loop, Is.Not.Null, "precondition: the engine sound has a loop");
            engineFile = ((SoundPathSpecifier) prototype.Loop!).Path.ToString();
        });
        await RunTicks(5);
        return new AudioScene(car, driver, passenger, nextDriver, engineFile);
    }

    private async Task AssertEngineInactiveAsync(AudioScene scene, bool expectStoppedRecord, string reason)
    {
        var soundSystem = Server.System<KsSharedContinuousSoundSystem>();
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(scene.Car);
            Assert.That(soundSystem.IsActive(scene.Car, comp.EngineSound), Is.False, reason);
            Assert.That(SEntMan.GetComponent<KsContinuousSoundComponent>(scene.Car).ActiveSince,
                Does.Not.ContainKey(comp.EngineSound));
            if (expectStoppedRecord)
            {
                Assert.That(SEntMan.GetComponent<KsContinuousSoundComponent>(scene.Car).StoppedAt,
                    Does.ContainKey(comp.EngineSound), "turning off is recorded");
            }
            else
            {
                Assert.That(SEntMan.GetComponent<KsContinuousSoundComponent>(scene.Car).ActiveSince, Is.Empty);
            }
        });
    }

    private async Task AssertClientEngineAsync(AudioScene scene, bool audible)
    {
        await Client.WaitAssertion(() =>
        {
            if (audible)
            {
                Assert.That(ClientClips(scene.Car), Does.Contain((scene.EngineFile, true)),
                    "the client plays the engine loop while the driver is present");
            }
            else
            {
                Assert.That(ClientClips(scene.Car).Any(clip => clip.File == scene.EngineFile), Is.False,
                    "the client stops playing the engine loop once no driver is present");
            }
        });
    }

    private async Task InsertDriverAndPassengerAsync(AudioScene scene)
    {
        await EnterAsDriverAsync(scene.Car, scene.Driver);
        await Server.WaitPost(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(scene.Car);
            SEntMan.System<KsClownCarSystem>().ForceInsert((scene.Car, comp), scene.Passenger);
        });
        await RunTicks(5);
        var soundSystem = Server.System<KsSharedContinuousSoundSystem>();
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(scene.Car);
            Assert.That(comp.Driver, Is.EqualTo(scene.Driver));
            Assert.That(soundSystem.IsActive(scene.Car, comp.EngineSound), "a driver present means the engine sound is on");
            Assert.That(SEntMan.GetComponent<KsContinuousSoundComponent>(scene.Car).ActiveSince,
                Does.ContainKey(comp.EngineSound));
        });
    }

    private async Task ExitDriverAsync(AudioScene scene)
    {
        await Server.WaitPost(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(scene.Car);
            SEntMan.System<KsClownCarSystem>().CompleteExit((scene.Car, comp), scene.Driver);
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(scene.Car);
            Assert.That(InCarContainer(scene.Car, scene.Passenger), "passenger remains inside");
            Assert.That(comp.Driver, Is.Null);
        });
        await AssertEngineInactiveAsync(scene, expectStoppedRecord: true,
            "a driverless car with passengers inside has no engine sound");
    }

    private async Task InsertNextDriverAsync(AudioScene scene)
    {
        await EnterAsDriverAsync(scene.Car, scene.NextDriver);
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(scene.Car);
            Assert.That(comp.Driver, Is.EqualTo(scene.NextDriver));
            Assert.That(Server.System<KsSharedContinuousSoundSystem>().IsActive(scene.Car, comp.EngineSound),
                "the new driver starts the engine sound again");
        });
    }

    [Test]
    public async Task EngineSoundIsActiveIffADriverIsPresentOnServerAndClient()
    {
        var scene = await SpawnAudioSceneAsync();
        await AssertEngineInactiveAsync(scene, expectStoppedRecord: false, "no driver at spawn, no engine sound");
        await AssertClientEngineAsync(scene, audible: false);

        await InsertDriverAndPassengerAsync(scene);
        await AssertClientEngineAsync(scene, audible: true);

        await ExitDriverAsync(scene);
        await AssertClientEngineAsync(scene, audible: false);

        await InsertNextDriverAsync(scene);
        await AssertClientEngineAsync(scene, audible: true);

        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(scene.NextDriver, MobState.Dead));
        await RunTicks(5);
        await AssertEngineInactiveAsync(scene, expectStoppedRecord: false, "a dead driver stops the engine sound");
        await AssertClientEngineAsync(scene, audible: false);
    }

    private async Task<(EntityUid Car, EntityUid Driver)> SpawnResistCarAsync()
    {
        EntityUid car = default;
        EntityUid driver = default;
        await Server.WaitPost(() =>
        {
            car = SEntMan.SpawnEntity(Car, Origin.Offset(new Vector2(1.5f, 0f)));
            driver = SpawnMob(Origin.Offset(new Vector2(1f, 0f)));
        });
        await RunTicks(5);
        await EnterAsDriverAsync(car, driver);
        await Server.WaitPost(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            SEntMan.System<KsClownCarSystem>().ForceInsert((car, comp), SPlayer);
        });
        await RunTicks(10);
        return (car, driver);
    }

    private async Task AssertResistBaselineAsync(EntityUid car, EntityUid driver, EntityUid clientCar)
    {
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            Assert.That(comp.Driver, Is.EqualTo(driver), "precondition: a separate driver");
            Assert.That(InCarContainer(car, SPlayer), "precondition: the player is a passenger");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(SPlayer));
            Assert.That(comp.ResistProgress, Is.Zero, "precondition: no resist progress yet");
        });
        await Client.WaitAssertion(() =>
        {
            var comp = CEntMan.GetComponent<KsClownCarComponent>(clientCar);
            Assert.That(CEntMan.HasComponent<KsClownCarOccupantComponent>(CPlayer), "precondition: client knows the occupant");
            Assert.That(comp.ResistProgress, Is.Zero);
        });
    }

    private async Task AssertClientPredictsAndServerHasNotAsync(EntityUid car, EntityUid clientCar)
    {
        var clientProgress = 0f;
        var serverProgress = 0f;
        await Client.WaitPost(() =>
            clientProgress = CEntMan.GetComponent<KsClownCarComponent>(clientCar).ResistProgress);
        await Server.WaitPost(() =>
            serverProgress = SEntMan.GetComponent<KsClownCarComponent>(car).ResistProgress);

        Assert.That(clientProgress, Is.GreaterThan(0f),
            "the passenger's client predicts resist progress the moment WASD is pressed");
        Assert.That(serverProgress, Is.Zero,
            "before the server has processed the input, proving it is client prediction and not server state");
    }

    private async Task AssertResistStatesAgreeAsync(EntityUid car, EntityUid clientCar)
    {
        var serverState = (Progress: 0f, NextResist: TimeSpan.Zero);
        await Server.WaitAssertion(() =>
        {
            var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            var occupant = SEntMan.GetComponent<KsClownCarOccupantComponent>(SPlayer);
            serverState = (comp.ResistProgress, occupant.NextResist);
            Assert.That(comp.ResistProgress, Is.GreaterThan(0f), "server recorded the resist attempt");
        });
        await Client.WaitAssertion(() =>
        {
            var comp = CEntMan.GetComponent<KsClownCarComponent>(clientCar);
            var occupant = CEntMan.GetComponent<KsClownCarOccupantComponent>(CPlayer);
            Assert.That(comp.ResistProgress, Is.EqualTo(serverState.Progress).Within(0.01f),
                "client ResistProgress agrees with the server");
            Assert.That(occupant.NextResist, Is.EqualTo(serverState.NextResist),
                "client NextResist (cooldown) agrees with the server");
        });
    }

    [Test]
    public async Task ClientBouncesCarSpriteScaleWhileMovingAndRestoresOnStop()
    {
        EntityUid car = default;
        await Server.WaitPost(() => car = SEntMan.SpawnEntity(Car, Origin.Offset(new Vector2(1.5f, 0f))));
        await RunTicks(5);
        await EnterAsDriverAsync(car, SPlayer);
        await RunTicks(5);

        var clientCar = ToClient(car);
        var amplitude = SEntMan.GetComponent<KsClownCarComponent>(car).MoveBounceAmplitude;
        Assert.That(amplitude, Is.GreaterThan(0f), "precondition: bounce amplitude is positive");
        Vector2 original = default;
        await Client.WaitAssertion(() => original = CEntMan.GetComponent<SpriteComponent>(clientCar).Scale);

        var maxDeviation = 0f;
        var aspectPreserved = true;
        await SetMovementKey(DirectionFlag.East, BoundKeyState.Down);
        try
        {
            var ticks = Math.Max(1, (int)STiming.TickRate / 2);
            for (var tick = 0; tick < ticks; tick++)
            {
                await RunTicks(1);
                await Client.WaitPost(() =>
                {
                    var scale = CEntMan.GetComponent<SpriteComponent>(clientCar).Scale;
                    maxDeviation = MathF.Max(maxDeviation,
                        MathF.Max(MathF.Abs(scale.X - original.X), MathF.Abs(scale.Y - original.Y)));
                    if (MathF.Abs(scale.X / original.X + scale.Y / original.Y - 2f) > 0.005f)
                        aspectPreserved = false;
                });
            }
        }
        finally
        {
            await SetMovementKey(DirectionFlag.East, BoundKeyState.Up);
        }

        Assert.That(maxDeviation, Is.GreaterThan(0.005f), "moving car sprite scale bounces");
        Assert.That(maxDeviation, Is.LessThanOrEqualTo(amplitude + 0.001f), "bounce stays within its amplitude");
        Assert.That(aspectPreserved, Is.True, "bounce stretches one axis and squashes the other");

        var restored = false;
        for (var tick = 0; tick < (int)STiming.TickRate * 5 && !restored; tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                var scale = CEntMan.GetComponent<SpriteComponent>(clientCar).Scale;
                restored = (scale - original).Length() < 0.001f;
            });
        }
        Assert.That(restored, Is.True, "scale restores once the car stops");
    }

    [Test]
    public async Task ResistIsPredictedOnTheClientAndAgreesWithTheServer()
    {
        var (car, driver) = await SpawnResistCarAsync();
        var clientCar = ToClient(car);
        await AssertResistBaselineAsync(car, driver, clientCar);

        var oldBias = await SetPredictTickBiasAsync(8);
        try
        {
            await SetMovementKey(DirectionFlag.East, BoundKeyState.Down);
            await AssertClientPredictsAndServerHasNotAsync(car, clientCar);
            await RunTicks(3);
            await SetMovementKey(DirectionFlag.East, BoundKeyState.Up);
            await RunTicks(10);
            await AssertResistStatesAgreeAsync(car, clientCar);
        }
        finally
        {
            await SetMovementKey(DirectionFlag.East, BoundKeyState.Up);
            await RestorePredictTickBiasAsync(oldBias);
        }
    }
}
