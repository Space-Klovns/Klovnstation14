#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Weapons.Hitscan.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Reflect;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Who is shown a reflected shot: everyone once, whoever fired it by their own client and the others by the server.
///         Shots here are fired on the server alone, so whatever the client shows was sent to it.
/// </summary>
[TestOf(typeof(ReflectSystem))]
[TestOf(typeof(HitscanReflectSystem))]
public sealed class KsReflectedShotFeedbackTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // something to be hit

    private const string Mirror = "KsReflectedShotTestMirror";
    private const string Shooter = "KsReflectedShotTestShooter";
    private const string Ray = "KsReflectedShotTestRay";
    private const string Bullet = "KsReflectedShotTestBullet";
    private const string Laser = "KsReflectedShotTestLaser";
    private const string Rifle = "KsReflectedShotTestRifle";
    private const string Sound = "/Audio/Effects/pop.ogg";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Shooter}
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        hard: true
        layer:
        - MobLayer
        mask:
        - MobMask

- type: entity
  parent: {Shooter}
  id: {Mirror}
  components:
  - type: Reflect
    reflectProb: 1
    spread: 0.0001 # as good as straight back; not 0, which NextAngle's min < max debug assert refuses
    soundOnReflect:
      path: {Sound}

- type: entity
  id: {Ray}
  components:
  - type: HitscanAmmo
  - type: HitscanBasicRaycast
  - type: HitscanReflect
  - type: HitscanBasicVisuals
    impactFlash:
      sprite: Objects/Weapons/Guns/Projectiles/projectiles.rsi
      state: impact_laser

- type: entity
  parent: BaseBullet
  id: {Bullet}
  components:
  - type: Reflective
    reflective:
    - NonEnergy

- type: entity
  id: {Laser}
  components:
  - type: Gun
    fireRate: 100
    minAngle: 0
    maxAngle: 0
    soundGunshot: null
  - type: BasicEntityAmmoProvider
    proto: {Ray}
    capacity: 10

- type: entity
  parent: {Laser}
  id: {Rifle}
  components:
  - type: BasicEntityAmmoProvider
    proto: {Bullet}
    capacity: 10
";

    /// <summary>
    ///     Nobody's client predicts an NPC's shot, so a bystander only hears of the reflection from the server.
    /// </summary>
    [Test]
    public async Task ABystanderSeesAndHearsAnotherShotReflected([Values(Laser, Rifle)] string gun)
    {
        var shooterUid = await Spawn(Shooter, new Vector2(0f, 2f));
        await Spawn(Mirror, new Vector2(4f, 2f));
        await Fire(shooterUid, gun);

        var (popup, sound) = await WaitForFeedback();
        Assert.That(popup, Is.True, "a bystander should see the popup of a reflected shot");
        Assert.That(sound, Is.True, "a bystander should hear a shot being reflected");
    }

    /// <summary>
    ///     The client that fired it has played the sound as it predicted the shot. The popup goes to it too, to be matched to
    ///         the one it predicted.
    /// </summary>
    [Test]
    public async Task TheShooterIsNotSentTheSoundItPredicted()
    {
        await Spawn(Mirror, new Vector2(4f, 0f));
        await Fire(SPlayer, Laser);

        var (popup, sound) = await WaitForFeedback();
        Assert.That(popup, Is.True, "the shooter should be sent the popup");
        Assert.That(sound, Is.False, "the shooter should not hear the reflection twice");
    }

    /// <summary>
    ///     The beam turned back is not the reflecting player's own shot: their client predicts none of it.
    /// </summary>
    [Test]
    public async Task WhoeverReflectsABeamSeesBothHalvesOfIt()
    {
        await Server.WaitPost(() =>
        {
            var reflectComponent = new ReflectComponent { ReflectProb = 1f, Spread = Angle.FromDegrees(0.0001) };
            SEntMan.AddComponent(SPlayer, reflectComponent);
        });
        var shooterUid = await Spawn(Shooter, new Vector2(4f, 0f));

        Assert.That(await CountBeamsSent(shooterUid, new Vector2(-1f, 0f)), Is.EqualTo(2),
            "the player should be shown the beam that came and the one they sent back");
    }

    [Test]
    public async Task WhoeverFiredABeamIsNotSentItsReflection()
    {
        await Spawn(Mirror, new Vector2(4f, 0f));
        Assert.That(await CountBeamsSent(SPlayer, new Vector2(1f, 0f)), Is.Zero,
            "the shooter's client predicted the whole shot, so the server must send it none of it");
    }

    private async Task<int> CountBeamsSent(EntityUid shooterUid, Vector2 direction)
    {
        var probe = Client.System<KsHitscanBeamProbeSystem>();
        await Client.WaitPost(() => probe.Received = 0);
        await Fire(shooterUid, Laser, direction);
        await RunTicks(10);
        return probe.Received;
    }

    private async Task<EntityUid> Spawn(string prototype, Vector2 offset)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() =>
            uid = SEntMan.SpawnEntity(prototype, new MapCoordinates(Transform.GetWorldPosition(SPlayer) + offset, MapData.MapId)));
        await RunTicks(5);
        return uid;
    }

    private async Task Fire(EntityUid shooterUid, string gunPrototype, Vector2? direction = null)
    {
        await Server.WaitAssertion(() =>
        {
            var origin = Transform.GetMapCoordinates(shooterUid);
            var gunUid = SEntMan.SpawnEntity(gunPrototype, origin);
            var target = Transform.ToCoordinates(MapData.MapUid, origin.Offset((direction ?? new Vector2(1f, 0f)) * 4f));
            Assert.That(SGun.AttemptShoot(shooterUid, (gunUid, SEntMan.GetComponent<GunComponent>(gunUid)), target), "the gun failed to fire");
        });
    }

    /// <summary>
    ///     Whether the client showed the popup, and played the sound, of a reflection within a second.
    /// </summary>
    private async Task<(bool Popup, bool Sound)> WaitForFeedback()
    {
        var popup = false;
        var sound = false;
        for (var i = 0; i < Server.Timing.TickRate; i++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                var text = Client.ResolveDependency<ILocalizationManager>().GetString("reflect-shot");
                popup |= Client.System<Content.Client.Popups.PopupSystem>().WorldLabels.Any(label => label.Text.Contains(text));

                var audioQuery = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
                while (audioQuery.MoveNext(out _, out var audioComponent))
                    sound |= audioComponent.FileName == Sound;
            });
        }

        return (popup, sound);
    }
}
