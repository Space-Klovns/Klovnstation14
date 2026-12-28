#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Atmos.EntitySystems;
using Content.Shared.Emag.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The air grenade compressor takes an emag that does something to it, once, and no other.
/// </summary>
[TestOf(typeof(SharedGasGrenadeCompressorSystem))]
public sealed class KsGasGrenadeCompressorEmagTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Compressor = "GasGrenadeCompressor";
    private readonly EntProtoId _emag = "KsGasGrenadeCompressorEmagTestEmag";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGasGrenadeCompressorEmagTestEmag
  components:
  - type: Emag
";

    [Test]
    public async Task TestOnlyTheFirstInteractionEmagIsTaken()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var coordinates = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var userUid = SEntMan.SpawnEntity(null, coordinates);
            var emagUid = SEntMan.SpawnEntity(_emag, coordinates);
            var compressorUid = SEntMan.SpawnEntity(Compressor, coordinates);
            var emagSystem = SEntMan.System<EmagSystem>();

            Assert.That(emagSystem.TryEmagEffect(emagUid, userUid, compressorUid, customEmagType: EmagType.Access), Is.False,
                "it has no access to break");
            Assert.That(emagSystem.TryEmagEffect(emagUid, userUid, compressorUid, customEmagType: EmagType.Interaction));
            Assert.That(emagSystem.CheckFlag(compressorUid, EmagType.Interaction));
            Assert.That(emagSystem.TryEmagEffect(emagUid, userUid, compressorUid, customEmagType: EmagType.Interaction), Is.False,
                "a second emag would be spent on nothing");
        });
    }
}
