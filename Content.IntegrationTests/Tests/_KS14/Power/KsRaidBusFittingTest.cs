#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Light;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Power;

/// <summary>
///     Content: the facility's bus lights that are real fittings (the sodium lamp and the dim red and sodium lamps of
///         the corridors) on a strip of floor with a test plant and a stray live cable under each fitting, which must never keep it lit. Each shines in the colour of the tube in it while the
///         plant runs, goes dark when the plant is switched off and shines again when it is back, and goes dark and
///         stays dark when the tube is smashed or taken out, however live the bus. The client sees the colour: its glow
///         layer takes the tube's colour.
/// </summary>
[TestFixture]
public sealed class KsRaidBusFittingTest : GameTest
{
    private const int SettleTicks = 10;

    // Enough to break a tube in its fitting, far short of destroying the fitting.
    private const int FittingDamage = 10;

    private readonly EntProtoId _generator = "KsTestBusFittingGenerator";
    private readonly EntProtoId _injector = "KsTestBusFittingInjector";
    private readonly EntProtoId _strayGenerator = "KsTestBusFittingStrayGenerator";

    private static readonly EntProtoId CablePrototype = "CableApcExtension";

    private static readonly Vector2i GeneratorTile = new(0, 0);
    private static readonly Vector2i InjectorTile = new(1, 0);
    private static readonly Vector2i FittingTile = new(3, 0);

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBusFittingGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 10000
    supplyRampRate: 10000
    supplyRampTolerance: 10000
  - type: KsPowerSwitch

# A live supply on the cable the fitting stands on, whatever the plant does: a fitting that is not on the bus stays lit by it.
- type: entity
  id: KsTestBusFittingStrayGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 10000
    supplyRampRate: 10000
    supplyRampTolerance: 10000

- type: entity
  id: KsTestBusFittingInjector
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
    powerLoad: 500
  - type: ExtensionCableReceiver
    receptionRange: 0
  - type: KsPowerSwitch
  - type: KsPowerBusSource
";

    public enum Loss
    {
        PlantOff,
        TubeSmashed,
        TubeTakenOut,
    }

    [Test]
    [TestCase("KsBusLightRedDim", Loss.PlantOff)]
    [TestCase("KsBusLightRedDim", Loss.TubeSmashed)]
    [TestCase("KsBusLightRedDim", Loss.TubeTakenOut)]
    [TestCase("KsBusLightSodiumDim", Loss.PlantOff)]
    [TestCase("KsBusLightSodiumDim", Loss.TubeSmashed)]
    [TestCase("KsBusLightSodiumDim", Loss.TubeTakenOut)]
    [TestCase("KsBusLightSodium", Loss.PlantOff)]
    [TestCase("KsBusLightSodium", Loss.TubeSmashed)]
    [TestCase("KsBusLightSodium", Loss.TubeTakenOut)]
    public async Task FittingShinesInItsTubesColourAndGoesDarkWhenLost(string fittingId, Loss loss)
    {
        EntProtoId fittingPrototype = fittingId;
        var testMap = await Pair.CreateTestMap();
        EntityUid generator = default;
        EntityUid fitting = default;

        // The colour the light has to be: the tube's, read from the tube prototype the fitting spawns with.
        var factory = Server.ResolveDependency<IComponentFactory>();
        Assert.That(SProtoMan.Index(fittingPrototype).TryGetComponent<PoweredLightComponent>(out var poweredLight, factory), Is.True);
        Assert.That(poweredLight!.HasLampOnSpawn, Is.Not.Null, $"{fittingPrototype} spawns without a tube");
        Assert.That(SProtoMan.Index(poweredLight.HasLampOnSpawn!.Value).TryGetComponent<LightBulbComponent>(out var tubeBulb, factory), Is.True);
        var tubeColor = tubeBulb!.Color;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x <= FittingTile.X; x++)
                mapSystem.SetTile(testMap.Grid, new Vector2i(x, 0), testMap.Tile.Tile);

            EntityCoordinates At(Vector2i tile) => mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);

            SEntMan.SpawnAtPosition(CablePrototype, At(GeneratorTile));
            SEntMan.SpawnAtPosition(CablePrototype, At(InjectorTile));
            generator = SEntMan.SpawnAtPosition(_generator, At(GeneratorTile));
            SEntMan.SpawnAtPosition(_injector, At(InjectorTile));
            SEntMan.SpawnAtPosition(CablePrototype, At(FittingTile));
            SEntMan.SpawnAtPosition(_strayGenerator, At(FittingTile));
            fitting = SEntMan.SpawnAtPosition(fittingPrototype, At(FittingTile));
        });

        await Pair.RunTicksSync(SettleTicks);
        await AssertLook(fitting, tubeColor, shining: true, "while the plant runs");

        switch (loss)
        {
            case Loss.PlantOff:
                await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(generator, false));
                await Pair.RunTicksSync(SettleTicks);
                await AssertLook(fitting, tubeColor, shining: false, "after the plant was switched off");

                await Server.WaitPost(() => SEntMan.System<KsPowerSwitchSystem>().SetOn(generator, true));
                await Pair.RunTicksSync(SettleTicks);
                await AssertLook(fitting, tubeColor, shining: true, "after the plant was switched back on");
                break;

            case Loss.TubeSmashed:
                await Server.WaitPost(() =>
                {
                    var damage = new DamageSpecifier();
                    damage.DamageDict.Add("Blunt", FittingDamage);
                    SEntMan.System<DamageableSystem>().TryChangeDamage(fitting, damage, ignoreResistances: true);
                });
                await Pair.RunTicksSync(SettleTicks);
                await Server.WaitAssertion(() => Assert.That(SComp<LightBulbComponent>(TubeOf(fitting)).State, Is.EqualTo(LightBulbState.Broken), "precondition: the hit broke the tube"));
                await AssertLook(fitting, tubeColor, shining: false, "after the tube was smashed, with the plant running");
                break;

            case Loss.TubeTakenOut:
                await Server.WaitPost(() => SEntMan.System<SharedPoweredLightSystem>().EjectBulb(fitting));
                await Pair.RunTicksSync(SettleTicks);
                await AssertLook(fitting, tubeColor, shining: false, "after the tube was taken out, with the plant running");
                break;
        }
    }

    private EntityUid TubeOf(EntityUid fitting)
    {
        var tube = SComp<PoweredLightComponent>(fitting).LightBulbContainer.ContainedEntity;
        Assert.That(tube, Is.Not.Null, "the fitting has no tube");
        return tube!.Value;
    }

    private async Task AssertLook(EntityUid fitting, Color tubeColor, bool shining, string when)
    {
        await Server.WaitAssertion(() =>
        {
            var light = SComp<Robust.Server.GameObjects.PointLightComponent>(fitting);
            Assert.That(light.Enabled, Is.EqualTo(shining), $"the fitting should {(shining ? "shine" : "be dark")} {when}");
            if (shining)
                Assert.That(light.Color, Is.EqualTo(tubeColor), $"the light should be the tube's colour {when}");
        });

        var clientFitting = ToClientUid(fitting);
        await Client.WaitAssertion(() =>
        {
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var spriteEntity = (clientFitting, CComp<SpriteComponent>(clientFitting));
            Assert.That(spriteSystem.LayerMapTryGet(spriteEntity, PoweredLightLayers.Glow, out var index, logMissing: false), Is.True, "the fitting has no glow layer");
            Assert.That(spriteSystem.TryGetLayer(spriteEntity, index, out var layer, logMissing: false), Is.True);
            Assert.That(layer!.Visible, Is.EqualTo(shining), $"the glow should be {(shining ? "shown" : "hidden")} on the client {when}");
            if (shining)
                Assert.That(layer.Color, Is.EqualTo(tubeColor), $"the glow should be the tube's colour on the client {when}");
        });
    }
}
