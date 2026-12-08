#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Projectiles;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A projectile laser goes through a window to hit the wall behind it, as a hitscan laser does, and hits the window
///         when that is what it's aimed at.
/// </summary>
[TestOf(typeof(KsPassesTransparentSystem))]
public sealed class KsPassesTransparentTest : GameTest
{
    private static readonly EntProtoId Gun = "WeaponLaserCarbineProjectile";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Wall = "WallSolid"; // opaque, and nothing but the laser damages it

    [TestCase(false)]
    [TestCase(true)]
    public async Task LaserGoesThroughGlassUnlessAimedAtIt(bool aimAtWindow)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid shooter = default, window = default, behind = default, gun = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x < 8; x++)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, 0), testMap.Tile.Tile);
            }

            shooter = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            window = SEntMan.SpawnEntity(Window, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            behind = SEntMan.SpawnEntity(Wall, new EntityCoordinates(testMap.Grid, 4.5f, 0.5f));
            gun = SEntMan.SpawnEntity(Gun, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            // Not aimed at the window: shot at the wall's tile with nothing clicked, as at empty floor past the glass.
            EntityUid? target = aimAtWindow ? window : null;
            var toCoordinates = SEntMan.GetComponent<TransformComponent>(aimAtWindow ? window : behind).Coordinates;
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooter, (gun, SEntMan.GetComponent<GunComponent>(gun)), toCoordinates, target),
                "The laser didn't fire.");
        });
        await Pair.RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Damage(window), aimAtWindow ? Is.GreaterThan(FixedPoint2.Zero) : Is.EqualTo(FixedPoint2.Zero),
                    aimAtWindow ? "The laser went through the window it was aimed at." : "The laser hit a window it wasn't aimed at.");
                Assert.That(Damage(behind), aimAtWindow ? Is.EqualTo(FixedPoint2.Zero) : Is.GreaterThan(FixedPoint2.Zero),
                    aimAtWindow ? "The laser aimed at the window went on to the wall behind it." : "The laser didn't reach the wall behind the window.");
            });
        });
    }

    /// <summary>
    ///     The laser's own damage type only.
    /// </summary>
    private FixedPoint2 Damage(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>()
            .GetPositiveDamage((uid, SEntMan.GetComponent<DamageableComponent>(uid)))
            .DamageDict.GetValueOrDefault("Heat");
    }
}
