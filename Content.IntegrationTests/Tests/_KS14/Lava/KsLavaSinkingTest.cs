using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Lava;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Lava;

/// <summary>
///     What lava does to whoever steps in: a mob in the middle of a lake is lost for good, and one at its shore is
///         only burnt.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLavaSystem))]
public sealed class KsLavaSinkingTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _lava = "KsLavaSinkingTestLava";
    private static readonly EntProtoId Mob = "MobHuman";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsLavaSinkingTestLava
  components:
  - type: Transform
    anchored: true
  - type: KsLava
    sinkDuration: 0.5
    damage:
      types:
        Heat: 5
";

    [Test]
    public async Task OnlyAMobInTheMiddleSinks()
    {
        var map = await Pair.CreateTestMap();
        EntityUid middleMobUid = default, shoreMobUid = default, proofMobUid = default;
        var sinkSeconds = 0d;

        await Server.WaitAssertion(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            EntityUid middleLavaUid = default, shoreLavaUid = default;
            for (var x = 0; x < 3; x++)
            {
                for (var y = 0; y < 3; y++)
                {
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
                    var lavaUid = SEntMan.SpawnEntity(_lava, new EntityCoordinates(map.Grid, x + 0.5f, y + 0.5f));
                    if (x == 1 && y == 1)
                        middleLavaUid = lavaUid;
                    else if (x == 0 && y == 0)
                        shoreLavaUid = lavaUid;
                }
            }

            sinkSeconds = SEntMan.GetComponent<KsLavaComponent>(middleLavaUid).SinkDuration.TotalSeconds;

            var middleCoordinates = new EntityCoordinates(map.Grid, 1.5f, 1.5f);
            middleMobUid = SEntMan.SpawnEntity(Mob, middleCoordinates);
            proofMobUid = SEntMan.SpawnEntity(Mob, middleCoordinates);
            SEntMan.EnsureComponent<KsLavaProofComponent>(proofMobUid);
            shoreMobUid = SEntMan.SpawnEntity(Mob, new EntityCoordinates(map.Grid, 0.5f, 0.5f));

            StepIn(middleLavaUid, middleMobUid);
            StepIn(middleLavaUid, proofMobUid);
            StepIn(shoreLavaUid, shoreMobUid);

            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(shoreMobUid), Is.GreaterThan(FixedPoint2.Zero),
                "a mob at the shore was not burnt");
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(proofMobUid), Is.EqualTo(FixedPoint2.Zero),
                "a lava-proof mob was burnt");
        });

        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int)(sinkSeconds * tickRate) + 5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(middleMobUid), Is.False, "a mob surrounded by lava did not sink");
            Assert.That(SEntMan.EntityExists(shoreMobUid), "a mob at the shore sank");
            Assert.That(SEntMan.EntityExists(proofMobUid), "a lava-proof mob sank");
        });
    }

    private void StepIn(EntityUid lavaUid, EntityUid tripperUid)
    {
        var ev = new StepTriggeredOffEvent(lavaUid, tripperUid);
        SEntMan.EventBus.RaiseLocalEvent(lavaUid, ref ev);
    }
}
