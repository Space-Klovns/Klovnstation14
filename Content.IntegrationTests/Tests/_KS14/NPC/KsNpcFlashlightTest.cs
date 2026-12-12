#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Light;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Light;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Raid NPCs carrying a flashlight: the pieces it is built from.
/// </summary>
public sealed class KsNpcFlashlightTest : GameTest
{
    // Light levels need a server light tree, which the server only builds if told to at startup.
    public override PoolSettings PoolSettings => new() { ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsFlashlightTestConeLight
  components:
  - type: PointLight
    radius: 6
    energy: 5
    lightMask: ConeSingle
    autoRot: true
";

    private readonly EntProtoId _coneLight = "KsFlashlightTestConeLight";
    private readonly ProtoId<LightMaskPrototype> _coneMask = "ConeSingle";

    /// <summary>
    ///     The point <see cref="KsLightMaskBlindSpot"/> names gets nothing from the light, by the engine's own
    ///         maths, however the light is turned; the point opposite it, in front of the light, is lit.
    /// </summary>
    [Test]
    public async Task TestBlindSpotIsUnlitByItsOwnLight()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var prototypeManager = server.ResolveDependency<IPrototypeManager>();
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var transformSystem = entManager.System<SharedTransformSystem>();
            var lightLevelSystem = entManager.System<LightLevelSystem>();
            var lightEntity = entManager.SpawnEntity(_coneLight, map.MapCoords);
            var lightComponent = entManager.GetComponent<PointLightComponent>(lightEntity);
            var mask = prototypeManager.Index(_coneMask);
            var lightPosition = transformSystem.GetMapCoordinates(lightEntity);


            for (var turn = 0; turn < 8; turn++)
            {
                var rotation = Angle.FromDegrees(turn * 45);
                transformSystem.SetWorldRotation(lightEntity, rotation);

                Assert.That(KsLightMaskBlindSpot.TryGetDirection(lightComponent, mask, rotation, out var direction),
                    $"a single cone leaves a direction unreached (turned {rotation.Degrees} degrees)");

                var behind = lightPosition.Offset(direction.ToWorldVec() * 0.3f);
                var ahead = lightPosition.Offset(-direction.ToWorldVec() * 0.3f);
                Assert.That(lightLevelSystem.CalculateLightLevel(behind), Is.EqualTo(0f),
                    $"the blind spot should be unlit (turned {rotation.Degrees} degrees)");
                Assert.That(lightLevelSystem.CalculateLightLevel(ahead), Is.GreaterThan(0f),
                    $"the point opposite it should be lit, or the test proves nothing (turned {rotation.Degrees} degrees)");
            }
        });
    }
}
