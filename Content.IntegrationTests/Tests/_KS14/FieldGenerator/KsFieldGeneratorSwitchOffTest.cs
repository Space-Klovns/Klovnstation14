#nullable enable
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
";

    // The generators at (0, 0) facing north and (0, 2) facing south, the field from one to the other; the player at
    // (1, 0), beside the first generator, outside the field.
    private static readonly Vector2i FirstGeneratorTile = new(0, 0);
    private static readonly Vector2i SecondGeneratorTile = new(0, 2);
    private static readonly Vector2i PlayerTile = new(1, 0);

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task PlayerSwitchesOffAGeneratorBehindItsOwnField(bool delayed)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid first = default;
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

            var generatorPrototype = delayed ? _delayedGenerator : _instantGenerator;
            first = SEntMan.SpawnAtPosition(generatorPrototype, At(FirstGeneratorTile));
            transformSystem.SetLocalRotation(first, Angle.FromDegrees(180));
            var second = SEntMan.SpawnAtPosition(generatorPrototype, At(SecondGeneratorTile));
            transformSystem.SetLocalRotation(second, Angle.Zero);

            powerReceiverSystem.SetNeedsPower(first, false);
            powerReceiverSystem.SetNeedsPower(second, false);

            playerUid = SEntMan.SpawnAtPosition(HumanPrototype, At(PlayerTile));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, playerUid);
        });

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

        await ClientActivate(first);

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
    ///     A use of <paramref name="targetUid"/> by the player, through the client's input system as a click goes.
    /// </summary>
    private async Task ClientActivate(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SComp<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<IInputManager>();
                var function = ContentKeyFunctions.ActivateItemInWorld;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
