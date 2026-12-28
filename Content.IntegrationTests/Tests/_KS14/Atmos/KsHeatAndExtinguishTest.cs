#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Tiles;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.EntityEffects;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Temperature.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     An explosion heats what it sets alight only when its type says how much, and an extinguishing reagent takes fire
///         stacks off by how much of it lands rather than putting any fire out, while smothering and wading into water
///         still do.
/// </summary>
[TestFixture]
[TestOf(typeof(FlammableSystem))]
public sealed class KsHeatAndExtinguishTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string SolutionName = "beaker";

    private readonly ProtoId<ExplosionPrototype> _coldExplosion = "KsTestColdExplosion";
    private readonly ProtoId<ExplosionPrototype> _hotExplosion = "KsTestHotExplosion";
    private readonly ProtoId<ExplosionPrototype> _solutionOnlyExplosion = "KsTestSolutionOnlyExplosion";
    private readonly EntProtoId _heated = "KsTestHeatedThing";
    private readonly EntProtoId _shielded = "KsTestShieldedThing";
    private readonly EntProtoId _burner = "KsTestBurner";
    private static readonly EntProtoId Beaker = "Beaker";
    private static readonly ProtoId<ExplosionPrototype> FireBomb = "FireBomb";
    private static readonly ProtoId<ReagentPrototype> Water = "Water";
    private static readonly EntProtoId WaterTile = "FloorWaterEntity";

    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestColdExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  fireStacks: 2

- type: explosion
  id: KsTestHotExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  fireStacks: 2
  ksBodyHeatPerFireStack: 50000
  ksSolutionHeatPerFireStack: 500

- type: explosion
  id: KsTestSolutionOnlyExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  fireStacks: 2
  ksSolutionHeatPerFireStack: 500

- type: entity
  parent: KsTestHeatedThing
  id: KsTestShieldedThing
  components:
  - type: TemperatureProtection
    coefficient: 0

- type: entity
  id: KsTestHeatedThing
  components:
  - type: Solution
    id: beaker
    solution:
      maxVol: 50
  - type: Temperature
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        density: 185

- type: entity
  id: KsTestBurner
  components:
  - type: Flammable
    damage:
      types:
        Heat: 1
  - type: Reactive
    groups:
      Extinguish: [ Touch ]
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        density: 185
";

    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task ExplosionHeatsOnlyWhenItsTypeSays(bool heatsBodies, bool heatsSolutions)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var explosionId = heatsBodies ? _hotExplosion : heatsSolutions ? _solutionOnlyExplosion : _coldExplosion;

        // Each thing in the blast has a twin far from it, so anything else that warms or cools them cancels out.
        (EntityUid InBlast, EntityUid Control) thing = default;
        (EntityUid InBlast, EntityUid Control) shielded = default;
        (EntityUid InBlast, EntityUid Control) beaker = default;

        await server.WaitPost(() =>
        {
            var solutionContainerSystem = server.System<SharedSolutionContainerSystem>();
            var inBlast = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            var farAway = new EntityCoordinates(testMap.Grid, 8.5f, 8.5f);

            EntityUid SpawnFilled(EntProtoId prototype, EntityCoordinates coordinates)
            {
                var uid = server.EntMan.SpawnAtPosition(prototype, coordinates);
                Assert.That(solutionContainerSystem.TryGetSolution(uid, SolutionName, out var solutionEntity, out _));
                solutionContainerSystem.TryAddReagent(solutionEntity!.Value, Water.Id, FixedPoint2.New(10), out _);
                return uid;
            }

            thing = (SpawnFilled(_heated, inBlast), SpawnFilled(_heated, farAway));
            shielded = (SpawnFilled(_shielded, inBlast), SpawnFilled(_shielded, farAway));
            beaker = (SpawnFilled(Beaker, inBlast), SpawnFilled(Beaker, farAway));

            var epicenter = server.System<SharedTransformSystem>().ToMapCoordinates(inBlast);
            server.System<ExplosionSystem>().QueueExplosion(epicenter, explosionId,
                totalIntensity: 1f, slope: 1f, maxTileIntensity: 1f, cause: null);
        });

        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var solutionContainerSystem = server.System<SharedSolutionContainerSystem>();
            var explosion = SProtoMan.Index(explosionId);

            float BodyTemperature(EntityUid uid) => server.EntMan.GetComponent<TemperatureComponent>(uid).Temperature;
            float BodyWarming((EntityUid InBlast, EntityUid Control) pair) => BodyTemperature(pair.InBlast) - BodyTemperature(pair.Control);
            Solution SolutionOf(EntityUid uid)
            {
                Assert.That(solutionContainerSystem.TryGetSolution(uid, SolutionName, out _, out var solution));
                return solution!;
            }
            float SolutionWarming((EntityUid InBlast, EntityUid Control) pair) => SolutionOf(pair.InBlast).Temperature - SolutionOf(pair.Control).Temperature;
            float ExpectedSolutionWarming(EntityUid uid) => heatsSolutions
                ? explosion.FireStacks!.Value * explosion.KsSolutionHeatPerFireStack / SolutionOf(uid).GetHeatCapacity(SProtoMan)
                : 0f;

            Assert.That(server.EntMan.HasComponent<TemperatureComponent>(beaker.InBlast), Is.False, "the beaker has a temperature, so proves nothing");

            var heatCapacity = server.EntMan.GetComponent<TemperatureComponent>(thing.InBlast).HeatCapacity;
            var expectedBodyWarming = explosion.FireStacks!.Value * explosion.KsBodyHeatPerFireStack / heatCapacity;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(BodyWarming(thing), Is.EqualTo(expectedBodyWarming).Within(0.01f), "the body takes its heat per fire stack");
                Assert.That(BodyWarming(shielded), Is.EqualTo(0f).Within(0.001f), "heat protection did not keep the heat out");
                Assert.That(SolutionWarming(beaker), Is.EqualTo(ExpectedSolutionWarming(beaker.InBlast)).Within(0.5f),
                    "a thing with no temperature takes solution heat per fire stack");
                // A body that was given body heat has its solutions left alone, whether or not the heat got in.
                Assert.That(SolutionWarming(thing), Is.EqualTo(heatsBodies ? 0f : ExpectedSolutionWarming(thing.InBlast)).Within(0.5f),
                    "wrong solution heat in a thing with a temperature");
                Assert.That(SolutionWarming(shielded), Is.EqualTo(heatsBodies ? 0f : ExpectedSolutionWarming(shielded.InBlast)).Within(0.5f),
                    "wrong solution heat in a heat-protected thing");
            }
        });
    }

    /// <summary>
    ///     The firebomb gets its heat through the partial in <c>_KS14/Explosion/Partials/firebomb.yml</c>, and keeps
    ///         upstream's fire and damage.
    /// </summary>
    [Test]
    public void FireBombHeats()
    {
        var fireBomb = SProtoMan.Index(FireBomb);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fireBomb.KsBodyHeatPerFireStack, Is.GreaterThan(0f), "the firebomb heats no body");
            Assert.That(fireBomb.KsSolutionHeatPerFireStack, Is.GreaterThan(0f), "the firebomb heats no solution");
            Assert.That(fireBomb.FireStacks, Is.GreaterThan(0f), "the firebomb lost upstream's fire");
            Assert.That(fireBomb.DamagePerIntensity.DamageDict, Is.Not.Empty, "the firebomb lost upstream's damage");
        }
    }

    [Test]
    public async Task WaterTakesStacksOffByHowMuchLands()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var flammableSystem = server.System<FlammableSystem>();
            var reactiveSystem = server.System<ReactiveSystem>();
            var burnerUid = server.EntMan.SpawnAtPosition(_burner, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            var flammable = server.EntMan.GetComponent<FlammableComponent>(burnerUid);

            flammableSystem.SetFireStacks(burnerUid, flammable.MaximumFireStacks, flammable, ignite: true);
            Assert.That(flammable.OnFire, "the test fire did not light");

            // What one unit takes off, measured on the fire itself so the test follows the reagent's numbers.
            var before = flammable.FireStacks;
            reactiveSystem.ReactionEntity(burnerUid, ReactionMethod.Touch, new ReagentQuantity(Water.Id, FixedPoint2.New(1)));
            var perUnit = before - flammable.FireStacks;
            Assert.That(perUnit, Is.GreaterThan(0f), "water took nothing off");
            Assert.That(flammable.OnFire, "a unit of water put out a full fire");

            // Enough to cover what is left, and two units more, which stay on as wetness.
            var unitsToCover = (int)MathF.Ceiling(flammable.FireStacks / perUnit) + 2;
            var expectedWet = flammable.FireStacks - unitsToCover * perUnit;
            reactiveSystem.ReactionEntity(burnerUid, ReactionMethod.Touch, new ReagentQuantity(Water.Id, FixedPoint2.New(unitsToCover)));
            Assert.That(flammable.OnFire, Is.False, "water that covered the fire left it burning");
            Assert.That(flammable.FireStacks, Is.EqualTo(MathF.Max(expectedWet, flammable.MinimumFireStacks)).Within(0.001f),
                "what was left over did not stay on as wetness");
        });
    }

    [Test]
    public async Task WaterTilePutsOutAnyFire()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var burnerUid = server.EntMan.SpawnAtPosition(_burner, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            var flammable = server.EntMan.GetComponent<FlammableComponent>(burnerUid);
            server.System<FlammableSystem>().SetFireStacks(burnerUid, flammable.MaximumFireStacks, flammable, ignite: true);
            Assert.That(flammable.OnFire, "the test fire did not light");

            // What stepping on the tile applies.
            var waterPrototype = SProtoMan.Index(WaterTile);
            Assert.That(waterPrototype.TryGetComponent(out TileEntityEffectComponent? tileEffectComponent, server.EntMan.ComponentFactory));
            var effects = tileEffectComponent!.Effects;
            server.System<SharedEntityEffectsSystem>().ApplyEffects(burnerUid, effects.ToArray());
            Assert.That(flammable.OnFire, Is.False, "wading into water left a full fire burning");
            Assert.That(flammable.FireStacks, Is.LessThan(0f), "wading into water left no wetness behind");
        });
    }

    [Test]
    public async Task SmotheringPutsAnyFireOut()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var burnerUid = server.EntMan.SpawnAtPosition(_burner, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            var flammable = server.EntMan.GetComponent<FlammableComponent>(burnerUid);
            server.System<FlammableSystem>().SetFireStacks(burnerUid, flammable.MaximumFireStacks, flammable, ignite: true);
            Assert.That(flammable.OnFire, "the test fire did not light");

            var smother = new ExtinguishEvent { FireStacksAdjustment = 0f, KsSmother = true };
            server.EntMan.EventBus.RaiseLocalEvent(burnerUid, ref smother);
            Assert.That(flammable.OnFire, Is.False, "smothering left a full fire burning");
            Assert.That(flammable.FireStacks, Is.Zero);
        });
    }
}
