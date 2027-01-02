#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Administration;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     What has taken more damage than it breaks at, but still stands and blocks air, such as a broken door, doesn't stop an
///         explosion, nor break it.
/// </summary>
[TestFixture]
[TestOf(typeof(ExplosionSystem))]
public sealed class KsExplosionBrokenBlockersTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    /// <summary>
    ///     Of the room that is all blockers, except for the tile the explosion is on.
    /// </summary>
    private const int Radius = 4;

    private const float Slope = 10f;

    private readonly EntProtoId _blocker = "KsTestBrokenBlocker";
    private readonly ProtoId<ExplosionPrototype> _explosion = "KsTestBrokenBlockerExplosion";

    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestBrokenBlockerExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3

- type: entity
  parent: BaseStructure
  id: KsTestBrokenBlocker
  components:
  - type: Airtight
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 50
      behaviors:
      - !type:DoActsBehavior
        acts: [ ""Breakage"" ]
";

    /// <param name="excess">How far past breaking they are, in steps an explosion of this slope grows by.</param>
    [Test]
    public async Task ExplosionGoesThroughWhatIsBroken([Values(0, 1, 2, 3, 4, 20)] int excess)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var damageableSystem = server.System<DamageableSystem>();
            var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 50 + excess * Slope / 2f } };

            for (var x = -Radius - 1; x <= Radius + 1; x++)
            {
                for (var y = -Radius - 1; y <= Radius + 1; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, tile, testMap.Tile.Tile);
                    if (tile == Vector2i.Zero || Math.Abs(x) > Radius || Math.Abs(y) > Radius)
                        continue;

                    var blockerUid = server.EntMan.SpawnAtPosition(_blocker, new EntityCoordinates(testMap.Grid, x + 0.5f, y + 0.5f));
                    damageableSystem.ChangeDamage(blockerUid, damage, ignoreResistances: true);
                }
            }

            var epicenter = server.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            var preview = server.System<ExplosionSystem>().GenerateExplosionPreview(new SpawnExplosionEuiMsg.PreviewRequest(epicenter, _explosion, totalIntensity: 5000f, Slope, maxIntensity: 100f));

            Assert.That(preview, Is.Not.Null);
            var reached = preview!.Tiles[server.EntMan.GetNetEntity(testMap.Grid.Owner)].Values.SelectMany(tiles => tiles).ToHashSet();
            Assert.That(reached, Does.Contain(new Vector2i(Radius + 1, 0)), "The explosion didn't get past what is broken.");
        });
    }
}
