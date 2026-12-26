#nullable enable
using Content.IntegrationTests.Tests._KS14.Extraction; // KS14
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.FieldGenerator;
using Content.Shared.Input;
using Content.Shared.Interaction;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.FieldGenerator;

/// <summary>
///     A player beside a generator whose field is up switches it off with a click, through the client's input and the
///         server's range and obstruction checks: the field stands on the generator's own tile and must not hide it from
///         the hand that turns it off. A generator with a switch-off delay keeps its field until the do-after completes;
///         one without drops it at once. The field still blocks what lies beyond it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFieldGeneratorSystem))]
public sealed class KsFieldGeneratorSwitchOffTest : GameTest
{
    // The player is left attached to a mob.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _delayedGenerator = "KsTestDelayedForcefieldGen";
    private readonly EntProtoId _instantGenerator = "KsTestInstantForcefieldGen";
    private readonly EntProtoId _switchedOffGenerator = "KsTestSwitchedOffForcefieldGen";

    private static readonly EntProtoId HumanPrototype = "MobHuman";

    /// <summary>
    ///     Ticks for the field to come up, and for state to reach the client.
    /// </summary>
    private const int SettleTicks = 10;

    // A forcefield as solid as a wall, filling its whole tile, the generators' own included.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsAtmosShield
  id: KsTestForcefield
  components:
  - type: Physics
    bodyType: Static
    canCollide: true
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
            bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer

- type: entity
  parent: KsAtmosShieldGenEnabled
  id: KsTestInstantForcefieldGen
  components:
  - type: KsFieldGenerator
    fieldProto: KsTestForcefield

- type: entity
  parent: KsTestInstantForcefieldGen
  id: KsTestDelayedForcefieldGen
  components:
  - type: KsFieldGenerator
    switchOffDelay: 1.5

- type: entity
  parent: KsTestInstantForcefieldGen
  id: KsTestSwitchedOffForcefieldGen
  components:
  - type: KsFieldGenerator
    enabled: false
";

    // The generators at (0, 0) facing north and (0, 2) facing south, the field from one to the other; the player at
    // (1, 0), beside the first generator, outside the field.
    private static readonly Vector2i FirstGeneratorTile = new(0, 0);
    private static readonly Vector2i SecondGeneratorTile = new(0, 2);
    private static readonly Vector2i PlayerTile = new(1, 0);

    // Beside the field, in reach of both generators.
    private static readonly Vector2i TileBetweenGenerators = new(1, 1);

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task PlayerSwitchesOffAGeneratorBehindItsOwnField(bool delayed)
    {
        var (testMap, first, _, playerUid) = await SetUpGeneratorsAsync(delayed ? _delayedGenerator : _instantGenerator, PlayerTile);

        await Pair.RunTicksSync(SettleTicks);

        var generator = SComp<KsFieldGeneratorComponent>(first);
        Assert.That(generator.Enabled, Is.True, "precondition: the generator starts enabled");
        Assert.That(generator.FieldUids, Is.Not.Empty, "precondition: the generators made a field");
        var delay = generator.SwitchOffDelay;
        Assert.That(delay > TimeSpan.Zero, Is.EqualTo(delayed), "precondition: the prototype's delay");

        await Server.WaitAssertion(() =>
        {
            // The field on the generator's tile still stands in the way of anything past it.
            var beyondGenerator = new EntityCoordinates(testMap.Grid, FirstGeneratorTile.X - 0.5f, FirstGeneratorTile.Y + 0.5f);
            Assert.That(SEntMan.System<SharedInteractionSystem>().InRangeUnobstructed(playerUid, beyondGenerator, range: 3f), Is.False,
                "the field should still block a reach past the generator");
        });

        await KsRaidTestHelpers.ClientActivate(Pair, first);

        if (!delayed)
        {
            await Pair.RunTicksSync(SettleTicks);
            Assert.That(generator.Enabled, Is.False, "the player could not switch off a generator with no delay behind its own field");
            Assert.That(generator.FieldUids, Is.Empty, "a generator with no delay kept its field");
            return;
        }

        // Halfway through the do-after nothing has changed.
        await Pair.RunTicksSync((int)(delay.TotalSeconds * Server.Timing.TickRate / 2));
        Assert.That(generator.Enabled, Is.True, "the generator switched off before the do-after completed");
        Assert.That(generator.FieldUids, Is.Not.Empty, "the field dropped before the do-after completed");

        await Pair.RunTicksSync((int)Math.Ceiling(delay.TotalSeconds * Server.Timing.TickRate) + SettleTicks);
        Assert.That(generator.Enabled, Is.False, "the player could not switch off a generator behind its own field: the do-after never completed");
        Assert.That(generator.FieldUids, Is.Empty, "the field stayed after the do-after completed");
    }

    /// <summary>
    ///     The player's client predicts the switch, but the field is the server's alone: a client that has switched both
    ///         generators on itself must not make its own, which nothing would ever delete.
    /// </summary>
    [Test]
    public async Task SwitchingBothGeneratorsOnMakesNoFieldOfTheClientsOwn()
    {
        var (_, first, second, _) = await SetUpGeneratorsAsync(_switchedOffGenerator, TileBetweenGenerators);
        await Pair.RunTicksSync(SettleTicks);
        Assert.That(SComp<KsFieldGeneratorComponent>(first).Enabled, Is.False, "precondition: the generators start switched off");

        await KsRaidTestHelpers.ClientActivate(Pair, first);
        await Pair.RunTicksSync(SettleTicks);
        await KsRaidTestHelpers.ClientActivate(Pair, second);
        await Pair.RunTicksSync(SettleTicks);

        var fieldCount = SComp<KsFieldGeneratorComponent>(second).FieldUids.Count;
        Assert.That(fieldCount, Is.GreaterThan(0), "precondition: the player switched both on and the server made a field");

        await Client.WaitAssertion(() =>
        {
            var clientSideCount = 0;
            var query = CEntMan.AllEntityQueryEnumerator<KsGeneratedFieldComponent>();
            while (query.MoveNext(out var fieldUid, out _))
            {
                if (CEntMan.IsClientSide(fieldUid))
                    clientSideCount++;
            }

            Assert.That(clientSideCount, Is.Zero, "the client made fields of its own");
        });
    }

    /// <summary>
    ///     Two powered generators facing each other, and the player's mob on <paramref name="playerTile"/>.
    /// </summary>
    private async Task<(TestMapData TestMap, EntityUid First, EntityUid Second, EntityUid Player)> SetUpGeneratorsAsync(EntProtoId generatorPrototype, Vector2i playerTile)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid first = default;
        EntityUid second = default;
        EntityUid playerUid = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var powerReceiverSystem = SEntMan.System<SharedPowerReceiverSystem>();
            for (var x = -1; x <= 1; x++)
            {
                for (var y = 0; y <= 2; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }

            EntityCoordinates At(Vector2i tile) => mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);

            first = SEntMan.SpawnAtPosition(generatorPrototype, At(FirstGeneratorTile));
            transformSystem.SetLocalRotation(first, Angle.FromDegrees(180));
            second = SEntMan.SpawnAtPosition(generatorPrototype, At(SecondGeneratorTile));
            transformSystem.SetLocalRotation(second, Angle.Zero);

            powerReceiverSystem.SetNeedsPower(first, false);
            powerReceiverSystem.SetNeedsPower(second, false);

            playerUid = SEntMan.SpawnAtPosition(HumanPrototype, At(playerTile));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, playerUid);
        });

        return (testMap, first, second, playerUid);
    }
}
