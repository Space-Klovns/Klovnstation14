#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.Components;
using Content.Shared._KS14.FieldGenerator;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.FieldGenerator;

/// <summary>
///     A generator with a switch-off delay keeps its field until the do-after completes; one without drops it at once.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFieldGeneratorSystem))]
public sealed class KsFieldGeneratorSwitchOffTest : GameTest
{
    private readonly EntProtoId _delayedGenerator = "KsTestDelayedShieldGen";
    private readonly EntProtoId _instantGenerator = "KsTestInstantShieldGen";
    private readonly EntProtoId _user = "KsTestSwitchOffUser";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsAtmosShieldGenEnabled
  id: KsTestInstantShieldGen

- type: entity
  parent: KsAtmosShieldGenEnabled
  id: KsTestDelayedShieldGen
  components:
  - type: KsFieldGenerator
    switchOffDelay: 1.5

- type: entity
  id: KsTestSwitchOffUser
  components:
  - type: Physics
    bodyType: Dynamic
  - type: DoAfter
";

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task SwitchOffWaitsForTheDoAfterOnlyWithADelay(bool delayed)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid first = default;
        EntityUid second = default;
        EntityUid user = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            for (var y = 0; y <= 2; y++)
                mapSystem.SetTile(testMap.Grid, new Vector2i(0, y), testMap.Tile.Tile);

            var generatorProto = delayed ? _delayedGenerator : _instantGenerator;
            first = SEntMan.SpawnEntity(generatorProto, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            transformSystem.SetLocalRotation(first, Angle.FromDegrees(180));
            second = SEntMan.SpawnEntity(generatorProto, new EntityCoordinates(testMap.Grid, 0.5f, 2.5f));
            transformSystem.SetLocalRotation(second, Angle.Zero);
            user = SEntMan.SpawnEntity(_user, new EntityCoordinates(testMap.Grid, 1f, 1f));

            SEntMan.GetComponent<ApcPowerReceiverComponent>(first).NeedsPower = false;
            SEntMan.GetComponent<ApcPowerReceiverComponent>(second).NeedsPower = false;
        });

        await Pair.RunTicksSync(10);

        var generator = SComp<KsFieldGeneratorComponent>(first);
        Assert.That(generator.Enabled, Is.True, "precondition: the generator starts enabled");
        Assert.That(generator.FieldUids, Is.Not.Empty, "precondition: the generators made a field");
        var delay = generator.SwitchOffDelay;
        Assert.That(delay > TimeSpan.Zero, Is.EqualTo(delayed), "precondition: the prototype's delay");

        await Server.WaitPost(() => SEntMan.System<SharedInteractionSystem>().InteractionActivate(
            user,
            first,
            checkCanInteract: false,
            checkUseDelay: false,
            checkAccess: false,
            complexInteractions: true));

        if (!delayed)
        {
            Assert.That(generator.Enabled, Is.False, "a generator with no delay did not switch off at once");
            Assert.That(generator.FieldUids, Is.Empty, "a generator with no delay kept its field");
            return;
        }

        // Halfway through the do-after nothing has changed.
        await Pair.RunTicksSync((int) (delay.TotalSeconds * Server.Timing.TickRate / 2));
        Assert.That(generator.Enabled, Is.True, "the generator switched off before the do-after completed");
        Assert.That(generator.FieldUids, Is.Not.Empty, "the field dropped before the do-after completed");

        await Pair.RunTicksSync((int) Math.Ceiling(delay.TotalSeconds * Server.Timing.TickRate) + 5);
        Assert.That(generator.Enabled, Is.False, "the generator did not switch off when the do-after completed");
        Assert.That(generator.FieldUids, Is.Empty, "the field stayed after the do-after completed");
    }
}
