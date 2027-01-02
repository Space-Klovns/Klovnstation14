#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Content.Shared.Localizations;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     The surplus frag grenade's blast reaches only the 3x3 around it, at its full intensity in the centre.
/// </summary>
[TestFixture]
[TestOf(typeof(ExplosionSystem))]
public sealed class KsSurplusFragGrenadeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Grenade = "KsGrenadeFragSurplus";
    private static readonly EntProtoId Pellet = "KsPelletClusterSurplus";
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
        ExplosiveComponent? explosive = null;

        await server.WaitPost(() =>
        {
            Assert.That(SProtoMan.Index(Grenade).TryGetComponent(out explosive, server.EntMan.ComponentFactory));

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
            server.System<ExplosionSystem>().QueueExplosion(epicenter, explosive!.ExplosionType, explosive.TotalIntensity,
                explosive.IntensitySlope, explosive.MaxIntensity, cause: null, canCreateVacuum: false);
        });

        await Pair.RunTicksSync(60);

        await server.WaitAssertion(() =>
        {
            var damageableSystem = server.System<DamageableSystem>();
            foreach (var (tile, uid) in targets)
            {
                var inside = Math.Abs(tile.X) <= 1 && Math.Abs(tile.Y) <= 1;
                var damage = (float)damageableSystem.GetTotalDamage(uid);
                if (inside)
                    Assert.That(damage, Is.GreaterThan(0f), $"the blast missed {tile}, inside the 3x3");
                else
                    Assert.That(damage, Is.Zero, $"the blast reached {tile}, outside the 3x3");
            }

            var centre = SProtoMan.Index<ExplosionPrototype>(explosive!.ExplosionType).DamagePerIntensity.GetTotal() * explosive.MaxIntensity;
            Assert.That((float)damageableSystem.GetTotalDamage(targets[Vector2i.Zero]), Is.EqualTo((float)centre).Within(0.01f),
                "the centre takes the blast at its full intensity");
        });
    }

    /// <summary>
    ///     The grenade and its fragment have their own Russian names, not the English ones or the lethal pellet's.
    /// </summary>
    [Test]
    public async Task HasRussianNames()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var localization = Pair.Server.ResolveDependency<ContentLocalizationManager>();
            using (localization.BeginCultureScope("ru-RU"))
            {
                foreach (var id in new[] { Grenade, Pellet })
                {
                    var prototype = SProtoMan.Index(id);
                    var name = localization.GetLocalizedPrototypeName(prototype);
                    Assert.That(name, Is.Not.EqualTo(prototype.Name), $"{id} has no Russian name.");
                    foreach (var parent in prototype.Parents!)
                    {
                        Assert.That(name, Is.Not.EqualTo(localization.GetLocalizedPrototypeName(SProtoMan.Index<EntityPrototype>(parent))),
                            $"{id} is named as its parent {parent} in Russian.");
                    }
                }
            }
        });
    }
}
