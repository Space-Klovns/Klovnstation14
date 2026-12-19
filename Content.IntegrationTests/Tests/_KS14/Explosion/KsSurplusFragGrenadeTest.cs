#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Content.Shared.Projectiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     The surplus frag grenade's blast reaches only the 3x3 around it, and blast plus every fragment comes to 125 at the
///         centre.
/// </summary>
[TestFixture]
public sealed class KsSurplusFragGrenadeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const float EpicenterDamage = 125f;

    private readonly EntProtoId _grenade = "KsGrenadeFragSurplus";
    private readonly EntProtoId _target = "KsTestFragTarget";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFragTarget
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: Inorganic
";

    [Test]
    public async Task BlastReachesOnlyTheTilesAround()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var targets = new Dictionary<Vector2i, EntityUid>();
        ExplosiveComponent explosive = default!;

        await server.WaitPost(() =>
        {
            Assert.That(SProtoMan.Index(_grenade).TryGetComponent(out explosive!, server.EntMan.ComponentFactory));

            var mapSystem = server.System<SharedMapSystem>();
            for (var x = -4; x <= 4; x++)
            {
                for (var y = -4; y <= 4; y++)
                    mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), testMap.Tile.Tile);
            }

            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                    targets[new Vector2i(x, y)] = server.EntMan.SpawnAtPosition(_target, new EntityCoordinates(testMap.Grid, x + 0.5f, y + 0.5f));
            }

            var epicenter = server.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            server.System<ExplosionSystem>().QueueExplosion(epicenter, explosive.ExplosionType, explosive.TotalIntensity,
                explosive.IntensitySlope, explosive.MaxIntensity, cause: null, canCreateVacuum: false);
        });

        await Pair.RunTicksSync(60);

        await server.WaitAssertion(() =>
        {
            var damageableSystem = server.System<DamageableSystem>();
            foreach (var (tile, uid) in targets)
            {
                var inside = Math.Abs(tile.X) <= 1 && Math.Abs(tile.Y) <= 1;
                var damage = (float) damageableSystem.GetTotalDamage(uid);
                if (inside)
                    Assert.That(damage, Is.GreaterThan(0f), $"the blast missed {tile}, inside the 3x3");
                else
                    Assert.That(damage, Is.Zero, $"the blast reached {tile}, outside the 3x3");
            }

            var centre = SProtoMan.Index<ExplosionPrototype>(explosive.ExplosionType).DamagePerIntensity.GetTotal() * explosive.MaxIntensity;
            Assert.That((float) damageableSystem.GetTotalDamage(targets[Vector2i.Zero]), Is.EqualTo((float) centre).Within(0.01f),
                "the centre takes the blast at its full intensity");
        });
    }

    [Test]
    public async Task BlastAndEveryFragmentMakeTheEpicenterDamage()
    {
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var factory = server.EntMan.ComponentFactory;
            var grenade = SProtoMan.Index(_grenade);
            Assert.That(grenade.TryGetComponent<ExplosiveComponent>(out var explosive, factory));
            Assert.That(grenade.TryGetComponent<ProjectileGrenadeComponent>(out var fragments, factory));
            Assert.That(SProtoMan.Index(fragments!.FillPrototype!.Value).TryGetComponent<ProjectileComponent>(out var fragment, factory));

            var blast = SProtoMan.Index<ExplosionPrototype>(explosive!.ExplosionType).DamagePerIntensity.GetTotal() * explosive.MaxIntensity;
            var total = (float) blast + fragments.Capacity * (float) fragment!.Damage.GetTotal();
            Assert.That(total, Is.EqualTo(EpicenterDamage).Within(0.01f));
        });
    }
}
