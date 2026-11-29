#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.HitRecoil;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.IntegrationTests.Fixtures.Attributes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     A hit on a crew vehicle's hull kicks the camera of whoever is inside, away from the source, harder for more
///         damage up to a cap, and not at all below a floor.
/// </summary>
[TestFixture]
public sealed class KsCrewVehicleHitRecoilTest : KsCrewVehicleViewTestBase
{
    private const float Scale = 1.5f;
    private const float Saturation = 100f;
    private const float MaxKick = 0.5f;
    private const float MinDamage = 10f;
    private const float UnlocatedFactor = 0.5f;

    private readonly ProtoId<DamageTypePrototype> _damageType = "Blunt";

    [TestPrototypes]
    private const string RecoilPrototypes = @"
- type: entity
  parent: KsCrewVehicleViewTestHull
  id: KsCrewVehicleRecoilTestHull
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: Inorganic
  - type: KsCrewVehicleHitRecoil
    scale: 1.5
    saturationDamage: 100
    maxKick: 0.5
    minDamage: 10
    unlocatedFactor: 0.5
  - type: KsCrewVehicleInterior
    cabinFront: East

- type: entity
  parent: KsCrewVehicleViewTestMob
  id: KsCrewVehicleRecoilTestMob
  components:
  - type: CameraRecoil
";

    private sealed record RecoilScene(VehicleScene Vehicle, EntityUid Mob, EntityUid Source);

    private async Task<RecoilScene> SetUpRecoilAsync(Angle hullRotation)
    {
        var vehicle = await SetUpVehicleAsync(new EntProtoId("KsCrewVehicleRecoilTestHull"));
        EntityUid mob = default, source = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetWorldRotation(vehicle.Hull, hullRotation);
            mob = SEntMan.SpawnAtPosition(new EntProtoId("KsCrewVehicleRecoilTestMob"),
                new EntityCoordinates(vehicle.InteriorGrid, new Vector2(2f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, mob);
            var hullPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(vehicle.Hull);
            source = SEntMan.Spawn(new EntProtoId("KsCrewVehicleViewTestMarker"),
                new MapCoordinates(hullPosition + new Vector2(-6f, 4f), vehicle.OutsideMapId));
        });
        await Pair.RunTicksSync(SettleTicks);
        return new RecoilScene(vehicle, mob, source);
    }

    /// <summary>Clears the client's kick, hits the hull for <paramref name="amount"/> and returns the kick it got.</summary>
    private async Task<Vector2> HitAsync(RecoilScene scene, float amount, bool withSource = true)
    {
        await Client.WaitPost(() => CComp<CameraRecoilComponent>(ToClientUid(scene.Mob)).CurrentKick = Vector2.Zero);
        await Server.WaitPost(() => SEntMan.System<DamageableSystem>().TryChangeDamage(scene.Vehicle.Hull,
            new DamageSpecifier(SProtoMan.Index(_damageType), FixedPoint2.New(amount)),
            ignoreResistances: true,
            origin: withSource ? scene.Source : null));
        await Pair.RunTicksSync(3);

        var kick = Vector2.Zero;
        await Client.WaitPost(() => kick = CComp<CameraRecoilComponent>(ToClientUid(scene.Mob)).CurrentKick);
        return kick;
    }

    /// <summary>
    ///     In a cabin that faces east, on a hull turned a quarter, the kick is along the line from the source through the
    ///         hull, in the interior's own axes.
    /// </summary>
    [Test]
    public async Task KickIsAwayFromTheSourceInTheInteriorFrame()
    {
        var hullRotation = Angle.FromDegrees(90d);
        var scene = await SetUpRecoilAsync(hullRotation);

        Vector2 expected = default;
        await Server.WaitPost(() =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var hullPosition = transformSystem.GetWorldPosition(scene.Vehicle.Hull);
            var away = Vector2.Normalize(hullPosition - transformSystem.GetWorldPosition(scene.Source));
            var cabinRotation = KsCrewVehicleHullFrame.GetCabinRotation(Direction.East);
            var anchor = new Vector2(2.5f, 3f);
            var hullTransform = KsCrewVehicleInteriorTransform.WorldToInterior(hullPosition + away, anchor, hullPosition,
                transformSystem.GetWorldRotation(scene.Vehicle.Hull), cabinRotation);
            expected = Vector2.Normalize(hullTransform - anchor);
        });

        var kick = await HitAsync(scene, Saturation / 2f);
        var expectedMagnitude = Scale * MaxKick * 0.5f;
        Assert.That(kick.Length(), Is.EqualTo(expectedMagnitude).Within(0.04f), "half the saturating damage kicks half as hard");
        var direction = Vector2.Normalize(kick);
        Assert.That(direction.X, Is.EqualTo(expected.X).Within(0.03f), $"kick {kick} should point along {expected}");
        Assert.That(direction.Y, Is.EqualTo(expected.Y).Within(0.03f), $"kick {kick} should point along {expected}");
    }

    [Test]
    public async Task KickGrowsWithDamageUpToTheCap()
    {
        var scene = await SetUpRecoilAsync(Angle.Zero);

        var small = (await HitAsync(scene, 20f)).Length();
        var larger = (await HitAsync(scene, 40f)).Length();
        var cap = (await HitAsync(scene, Saturation)).Length();
        var beyond = (await HitAsync(scene, Saturation * 10f)).Length();

        Assert.That(small, Is.GreaterThan(0f), "a hit above the floor kicks");
        Assert.That(larger, Is.EqualTo(small * 2f).Within(0.04f), "twice the damage, twice the kick");
        Assert.That(cap, Is.EqualTo(Scale * MaxKick).Within(0.04f), "saturating damage gives the full kick");
        Assert.That(beyond, Is.EqualTo(cap).Within(0.04f), "more damage than that kicks no harder");
    }

    [Test]
    public async Task HitBelowTheFloorDoesNothing()
    {
        var scene = await SetUpRecoilAsync(Angle.Zero);

        Assert.That((await HitAsync(scene, MinDamage - 1f)), Is.EqualTo(Vector2.Zero), "under the floor");
        Assert.That((await HitAsync(scene, MinDamage)).Length(), Is.GreaterThan(0f), "at the floor");
    }

    /// <summary>
    ///     With no source (an explosion names none) the kick is the hull's back, scaled down, and the same each time.
    /// </summary>
    [Test]
    public async Task HitWithNoSourceKicksBackwardsAtAReducedStrength()
    {
        var scene = await SetUpRecoilAsync(Angle.Zero);

        var kick = await HitAsync(scene, Saturation, withSource: false);
        Assert.That(kick.Length(), Is.EqualTo(Scale * MaxKick * UnlocatedFactor).Within(0.04f));

        var again = await HitAsync(scene, Saturation, withSource: false);
        Assert.That(again.X, Is.EqualTo(kick.X).Within(0.001f), "no randomness");
        Assert.That(again.Y, Is.EqualTo(kick.Y).Within(0.001f), "no randomness");
    }
}
