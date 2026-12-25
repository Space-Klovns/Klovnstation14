#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Gibbing;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Content.Shared.Prototypes;
using Content.Shared.Trigger.Components;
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
    private static readonly EntProtoId Mob = "MobHuman";
    private static readonly EntProtoId Minibomb = "SyndieMiniBomb";
    private static readonly ProtoId<ExplosionPrototype> UpstreamMinibombExplosion = "Minibomb";
    private readonly ProtoId<ExplosionPrototype> _damagingGibbingExplosion = "KsTestDamagingGibbingExplosion";
    private readonly ProtoId<ExplosionPrototype> _burningGibbingExplosion = "KsTestBurningGibbingExplosion";

    public sealed partial class KsGibListenerSystem : TestListenerSystem<BeingGibbedEvent>;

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

# Enough Blunt that the damage alone gibs a body.
- type: explosion
  id: KsTestDamagingGibbingExplosion
  damagePerIntensity:
    types:
      Blunt: 200
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  ksGibRadius: 1

- type: explosion
  id: KsTestBurningGibbingExplosion
  damagePerIntensity:
    types:
      Blunt: 0.1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  fireStacks: 5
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

            centreUid = server.EntMan.SpawnAtPosition(Mob, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            outerUid = server.EntMan.SpawnAtPosition(Mob, new EntityCoordinates(testMap.Grid, 3.5f, 0.5f));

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

    /// <summary>
    ///     A body that the blast's damage has gibbed already is not gibbed a second time.
    /// </summary>
    [Test]
    public async Task BodyIsGibbedOnlyOnce()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid bodyUid = default;
        TestListenerComponent listenerComponent = default!;

        await server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            bodyUid = server.EntMan.SpawnAtPosition(Mob, coordinates);

            // Held on to, as it goes with the body.
            listenerComponent = server.EntMan.EnsureComponent<TestListenerComponent>(bodyUid);

            server.System<ExplosionSystem>().QueueExplosion(server.System<SharedTransformSystem>().ToMapCoordinates(coordinates),
                _damagingGibbingExplosion, totalIntensity: 40f, slope: 5f, maxTileIntensity: 10f, cause: null, canCreateVacuum: false);
        });

        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.Deleted(bodyUid), "the body was not gibbed");
            Assert.That(listenerComponent.Events.GetValueOrDefault(typeof(BeingGibbedEvent))?.Count, Is.EqualTo(1),
                "the body should be gibbed exactly once");
        });
    }

    /// <summary>
    ///     A body that refuses to be destroyed is burned like anything else where the blast went off.
    /// </summary>
    [Test]
    public async Task BodyThatCannotBeGibbedStillBurns()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid bodyUid = default;

        await server.WaitPost(() =>
        {
            // Fire goes out without air.
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            server.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);

            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            bodyUid = server.EntMan.SpawnAtPosition(Mob, coordinates);
            server.EntMan.EnsureComponent<GodmodeComponent>(bodyUid);

            server.System<ExplosionSystem>().QueueExplosion(server.System<SharedTransformSystem>().ToMapCoordinates(coordinates),
                _burningGibbingExplosion, totalIntensity: 40f, slope: 5f, maxTileIntensity: 10f, cause: null, canCreateVacuum: false);
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.Deleted(bodyUid), Is.False, "a body with godmode was gibbed");
            Assert.That(server.EntMan.GetComponent<FlammableComponent>(bodyUid).OnFire, "the body where it went off was not set alight");
        });
    }

    /// <summary>
    ///     Explosion prototypes don't inherit, so the syndicate minibomb's blast is a copy of upstream's with a gib added.
    ///         This catches upstream changing theirs.
    /// </summary>
    [Test]
    public void SyndicateMinibombBlastMatchesUpstream()
    {
        var upstream = SProtoMan.Index(UpstreamMinibombExplosion);
        var minibomb = SProtoMan.Index(Minibomb);
        Assert.That(minibomb.TryGetComponent<ExplosiveComponent>(out var explosive, Server.EntMan.ComponentFactory));
        var ours = SProtoMan.Index<ExplosionPrototype>(explosive!.ExplosionType);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ours.DamagePerIntensity.DamageDict, Is.EquivalentTo(upstream.DamagePerIntensity.DamageDict));
            Assert.That(ours._tileBreakChance, Is.EqualTo(upstream._tileBreakChance));
            Assert.That(ours._tileBreakIntensity, Is.EqualTo(upstream._tileBreakIntensity));
            Assert.That(ours.TileBreakRerollReduction, Is.EqualTo(upstream.TileBreakRerollReduction));
            Assert.That(ours.Temperature, Is.EqualTo(upstream.Temperature));
            Assert.That(ours.FireStacks, Is.EqualTo(upstream.FireStacks));
            Assert.That(ours.LightColor, Is.EqualTo(upstream.LightColor));
            Assert.That(ours.TexturePath, Is.EqualTo(upstream.TexturePath));
            Assert.That(ours.FireStates, Is.EqualTo(upstream.FireStates));
            Assert.That(ours.IntensityPerState, Is.EqualTo(upstream.IntensityPerState));
        }
    }

    /// <summary>
    ///     The syndicate minibomb gibs through the partial in <c>_KS14/Explosion/Partials/syndicate_minibomb.yml</c>, and
    ///         keeps the rest of what upstream gave it: a partial that replaced the prototype would leave it no timer.
    /// </summary>
    [Test]
    public void SyndicateMinibombGibs()
    {
        var factory = Server.EntMan.ComponentFactory;
        var minibomb = SProtoMan.Index(Minibomb);
        Assert.That(minibomb.TryGetComponent<ExplosiveComponent>(out var explosive, factory));
        Assert.That(SProtoMan.Index<ExplosionPrototype>(explosive!.ExplosionType).KsGibRadius, Is.GreaterThan(0f),
            "the syndicate minibomb's blast gibs nothing");
        Assert.That(minibomb.HasComponent<TimerTriggerComponent>(componentFactory: factory), "the minibomb lost upstream's timer");
    }
}
