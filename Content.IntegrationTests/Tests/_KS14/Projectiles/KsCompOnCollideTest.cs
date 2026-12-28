#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.OnCollide.Comp;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Lava;
using Content.Shared.Interaction.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     A round that adds and takes components of what it hits does so to everything it hits, also when it goes through one
///         thing and into the next within a single tick, and so is never in contact with the first.
/// </summary>
[TestOf(typeof(CompOnCollideSystem))]
public sealed class KsCompOnCollideTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _round = "KsCompOnCollideTestRound";
    private readonly EntProtoId _target = "KsCompOnCollideTestTarget";

    [TestPrototypes]
    private const string Prototypes = @"
- type: Tag
  id: KsCompOnCollideTestTag

- type: entity
  id: KsCompOnCollideTestTarget
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: -0.5,-0.5,0.5,0.5
        layer:
        - Impassable
  - type: Damageable
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 100
      behaviors:
      - !type:DoActsBehavior
        acts: [ Destruction ]
  - type: Tag
    tags:
    - KsCompOnCollideTestTag
  - type: KsLavaProof

- type: entity
  id: KsCompOnCollideTestRound
  components:
  - type: Physics
    bodyType: Dynamic
    linearDamping: 0
  - type: Fixtures
    fixtures:
      projectile:
        shape:
          !type:PhysShapeAabb
          bounds: -0.1,-0.1,0.1,0.1
        hard: false
        mask:
        - Impassable
  - type: Projectile
    damage:
      types:
        Structural: 200
    penetrationThreshold: 1000
  - type: RemoveCompOnCollide
    taggedComponents:
      KsCompOnCollideTestTag:
      - type: KsLavaProof
  - type: AddCompOnCollide
    taggedComponents:
      KsCompOnCollideTestTag:
      - type: ComplexInteraction
";

    [Test]
    public async Task TestThingGoneThroughAndPastInOneTickIsChanged()
    {
        // A target hit once is still there after, to be looked at.
        await OverrideCVar(Side.Server, KsCCVars.GunPenetrationMinShots, 4f);

        var map = await Pair.CreateTestMap();
        var start = new Vector2(100.5f, 100.5f);
        EntityUid nearUid = default, farUid = default, besideUid = default, roundUid = default;

        await Server.WaitPost(() =>
        {
            nearUid = SEntMan.SpawnEntity(_target, new MapCoordinates(start + new Vector2(0f, 1f), map.MapId));
            farUid = SEntMan.SpawnEntity(_target, new MapCoordinates(start + new Vector2(0f, 3f), map.MapId));
            besideUid = SEntMan.SpawnEntity(_target, new MapCoordinates(start + new Vector2(3f, 1f), map.MapId));
            roundUid = SEntMan.SpawnEntity(_round, new MapCoordinates(start, map.MapId));

            // A round with no shooter goes through nothing.
            var shooterUid = SEntMan.SpawnEntity(null, new MapCoordinates(start, map.MapId));

            // Well past both of them in one tick.
            var speed = 6f * Server.ResolveDependency<IGameTiming>().TickRate;
            SEntMan.System<GunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: speed);
        });

        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            foreach (var (uid, name) in new[] { (nearUid, "what it went through"), (farUid, "what it hit next") })
            {
                Assert.That(SEntMan.EntityExists(uid), $"precondition: {name} outlasts one hit");
                Assert.That(SEntMan.HasComponent<KsLavaProofComponent>(uid), Is.False, $"{name} loses what the round takes");
                Assert.That(SEntMan.HasComponent<ComplexInteractionComponent>(uid), $"{name} gets what the round adds");
            }

            Assert.That(SEntMan.HasComponent<KsLavaProofComponent>(besideUid), "control: what the round misses is left alone");
        });
    }
}
