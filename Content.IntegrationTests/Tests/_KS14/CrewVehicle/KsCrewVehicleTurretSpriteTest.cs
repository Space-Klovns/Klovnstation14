#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.CrewVehicle.Turret;
using Content.Shared._KS14.CrewVehicle.Mounts;
using Content.Shared._KS14.CrewVehicle.Turret;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     A turret's sprite sits on the pivot of the hull drawing its viewer sees. From inside, that is the hull as the
///         backdrop draws it, turned with the hull so the cabin stays upright: its front up, its North drawing, whichever
///         way the hull faces and whether or not it stands on a grid.
/// </summary>
[TestOf(typeof(KsCrewVehicleTurretSpriteSystem))]
public sealed class KsCrewVehicleTurretSpriteTest : KsCrewVehicleDriveTestBase
{
    private readonly EntProtoId _turretHull = "KsCrewVehicleTurretSpriteTestHull";

    // A pivot a long way from the others in each drawing, so the wrong one shows.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsCrewVehicleDriveTestHull
  id: KsCrewVehicleTurretSpriteTestHull
  components:
  - type: KsCrewVehicleMounts
    mounts:
      turret:
        prototype: KsCrewVehicleTurretSpriteTestTurret
        offset: 0,0.2

- type: entity
  id: KsCrewVehicleTurretSpriteTestTurret
  components:
  - type: Sprite
    sprite: Structures/Furniture/chairs.rsi
    state: chair
    drawdepth: OverMobs
  - type: KsCrewVehicleWeapon
  - type: KsCrewVehicleTurretSprite
    pivotOffsets:
      South: 0,-0.5
      North: 0,0.5
      East: 0.5,0
      West: -0.5,0
";

    [TestCase(false)]
    [TestCase(true)]
    public async Task FromInsideTheTurretSitsOnTheBackdropsDrawing(bool offGrid)
    {
        var scene = await SpawnHullAsync(new Vector2(offGrid ? FloorRadius + 6f : 0f, 0f), _turretHull);
        await Server.WaitPost(() => Transform.SetWorldRotation(scene.Hull, Angle.FromDegrees(30d)));
        await PutInsideAsync(scene);
        await RunTicks(10);

        await Server.WaitAssertion(() =>
            Assert.That(SComp<TransformComponent>(scene.Hull).GridUid == null, Is.EqualTo(offGrid),
                offGrid ? "precondition: off the grid" : "precondition: on the grid"));

        await Client.WaitAssertion(() =>
        {
            var clientHull = CEntMan.GetEntity(SEntMan.GetNetEntity(scene.Hull));
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            EntityUid? turret = null;
            var query = CEntMan.AllEntityQueryEnumerator<KsCrewVehicleTurretSpriteComponent, KsCrewVehicleWeaponComponent>();
            while (query.MoveNext(out var uid, out _, out var weaponComponent))
            {
                if (weaponComponent.Vehicle == clientHull)
                    turret = uid;
            }

            Assert.That(turret, Is.Not.Null, "precondition: the client has the turret");
            var (turretPosition, turretRotation) = transformSystem.GetWorldPositionRotation(turret!.Value);
            var drawnAt = turretPosition + turretRotation.RotateVec(CEntMan.GetComponent<SpriteComponent>(turret.Value).Offset);

            var (hullPosition, hullRotation) = transformSystem.GetWorldPositionRotation(clientHull);
            var pivots = CEntMan.GetComponent<KsCrewVehicleTurretSpriteComponent>(turret.Value).PivotOffsets;
            var northPivot = hullPosition + (hullRotation - Direction.North.ToAngle()).RotateVec(pivots[Direction.North]);
            Assert.That(Vector2.Distance(drawnAt, northPivot), Is.LessThan(0.01f),
                $"drawn on the North drawing's pivot, {northPivot}, as the backdrop shows the hull from inside; not {drawnAt}");
        });
    }
}
