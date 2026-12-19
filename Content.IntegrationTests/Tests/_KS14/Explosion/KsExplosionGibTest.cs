#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     An explosion type with <see cref="ExplosionPrototype.KsGibRadius"/> gibs a body where it went off, however little it
///         hurts, and leaves bodies further out to the blast. One without it gibs nothing outright.
/// </summary>
[TestFixture]
[TestOf(typeof(ExplosionSystem))]
public sealed class KsExplosionGibTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly ProtoId<ExplosionPrototype> _gibbingExplosion = "KsTestGibbingExplosion";
    private readonly ProtoId<ExplosionPrototype> _plainExplosion = "KsTestNonGibbingExplosion";
    private readonly EntProtoId _mob = "MobHuman";
    private readonly EntProtoId _minibomb = "SyndieMiniBomb";

    // Hardly any damage, so only the gib could take a body apart.
    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestNonGibbingExplosion
  damagePerIntensity:
    types:
      Blunt: 0.1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3

- type: explosion
  id: KsTestGibbingExplosion
  damagePerIntensity:
    types:
      Blunt: 0.1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  ksGibRadius: 1
";

    [Test]
    public async Task GibsOnlyWhereItWentOff([Values] bool gibbing)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid centreUid = default;
        EntityUid outerUid = default;

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            for (var x = -6; x <= 6; x++)
            {
                for (var y = -6; y <= 6; y++)
                    mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), testMap.Tile.Tile);
            }

            centreUid = server.EntMan.SpawnAtPosition(_mob, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            outerUid = server.EntMan.SpawnAtPosition(_mob, new EntityCoordinates(testMap.Grid, 3.5f, 0.5f));

            var epicenter = server.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            server.System<ExplosionSystem>().QueueExplosion(epicenter, gibbing ? _gibbingExplosion : _plainExplosion,
                totalIntensity: 40f, slope: 5f, maxTileIntensity: 10f, cause: null, canCreateVacuum: false);
        });

        await Pair.RunTicksSync(60);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.Deleted(outerUid), Is.False, "a body outside the gib radius was gibbed");
            if (gibbing)
                Assert.That(server.EntMan.Deleted(centreUid), "the body where it went off was not gibbed");
            else
                Assert.That(server.EntMan.Deleted(centreUid), Is.False, "an explosion with no gib radius gibbed a body");
        });
    }

    [Test]
    public void SyndicateMinibombGibs()
    {
        Assert.That(SProtoMan.Index(_minibomb).TryGetComponent<ExplosiveComponent>(out var explosive, Server.EntMan.ComponentFactory));
        Assert.That(SProtoMan.Index<ExplosionPrototype>(explosive!.ExplosionType).KsGibRadius, Is.GreaterThan(0f));
    }
}
