using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Content.Shared.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// That gas emitters give off their gases.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFloodGasEmitterSystem))]
public sealed class KsFloodGasEmitterTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _emitter = "KsFloodGasEmitterTestEmitter";

    private readonly EntProtoId _limitedEmitter = "KsFloodGasEmitterTestLimited";

    private readonly EntProtoId _wall = "KsFloodGasEmitterTestWall";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsFloodGasEmitterTestEmitter
  components:
  - type: KsFloodGasEmitter
    # Far above what a second of releases comes to.
    maxPressure: 100000
    emissions:
    - gas: Ammonia
      moles: 2
      interval: 0.2
    - gas: NitrousOxide
      moles: 3
      interval: 0.2

- type: entity
  id: KsFloodGasEmitterTestLimited
  components:
  - type: KsFloodGasEmitter
    maxPressure: 50
    emissions:
    # One that no pressure turns to liquid at room temperature: a thousand moles of ammonia on a tile do condense a little.
    - gas: Nitrogen
      moles: 1000
      interval: 0.2

- type: entity
  id: KsFloodGasEmitterTestWall
  components:
  - type: Transform
    anchored: true
  - type: Airtight
";

    [Test]
    public async Task ReleasesItsGasesIntoItsTile()
    {
        var emitterUid = await SpawnWalledIn(_emitter);
        await Pair.RunTicksSync(Server.Timing.TickRate);

        await Server.WaitAssertion(() =>
        {
            var mixture = SEntMan.System<AtmosphereSystem>().GetTileMixture(emitterUid);
            Assert.That(mixture, Is.Not.Null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(mixture.GetMoles(Gas.Ammonia), Is.GreaterThan(0f), "No ammonia was released.");
                // Both are released as often as each other, 3 moles to 2.
                Assert.That(mixture.GetMoles(Gas.NitrousOxide), Is.EqualTo(mixture.GetMoles(Gas.Ammonia) * 1.5f).Within(0.01f),
                    "Not released in the amounts of their emissions.");
            }
        });
    }

    [Test]
    public async Task StopsAtItsMaximumPressure()
    {
        var emitterUid = await SpawnWalledIn(_limitedEmitter);
        // Several intervals, the first release of which is already over the maximum.
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            var mixture = SEntMan.System<AtmosphereSystem>().GetTileMixture(emitterUid);
            Assert.That(mixture, Is.Not.Null);
            Assert.That(mixture.GetMoles(Gas.Nitrogen), Is.EqualTo(1000f).Within(1f), "It kept releasing gas.");
        });
    }

    /// <summary>
    /// Every active tile costs the server, and there can be many growths in a nest that is full of gas.
    /// </summary>
    [Test]
    public async Task ATileAtItsMaximumPressureCanSettle()
    {
        var emitterUid = await SpawnWalledIn(_limitedEmitter);
        // Many intervals, as a tile can also be at rest for a moment between two of them.
        var ticksToSettle = Server.Timing.TickRate * 2;
        var quietTicks = 0;
        for (var tick = 0; tick < Server.Timing.TickRate * 60 && quietTicks < ticksToSettle; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                var gridUid = SComp<TransformComponent>(emitterUid).GridUid!.Value;
                quietTicks = SComp<GridAtmosphereComponent>(gridUid).ActiveTilesCount == 0 ? quietTicks + 1 : 0;
            });
        }

        Assert.That(quietTicks, Is.EqualTo(ticksToSettle), "The emitter kept its tile awake without giving off anything.");
    }

    private async Task<EntityUid> SpawnWalledIn(EntProtoId emitter)
    {
        var map = await Pair.CreateTestMap();
        // Walled in, or the gases would leave for space.
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
                    if (x != 0 || y != 0)
                        SSpawnAtPosition(_wall, mapSystem.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));
                }
            }

            SEntMan.EnsureComponent<GridAtmosphereComponent>(map.Grid.Owner);
        });
        await Pair.RunTicksSync(5);

        EntityUid emitterUid = default;
        await Server.WaitPost(() => emitterUid = SSpawnAtPosition(emitter, map.GridCoords));
        return emitterUid;
    }
}
