#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Projectiles;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     Lag-compensation ghosts exist for the server alone: no client is sent them, not even an admin observer, who sees
///         more visibility layers than anyone.
/// </summary>
[TestFixture]
[TestOf(typeof(LagCompProjectileSystem))]
public sealed class KsLagCompGhostVisibilityTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _target = "KsLagCompGhostVisibilityTestTarget";
    private readonly EntProtoId _round = "KsLagCompGhostVisibilityTestRound";
    private readonly EntProtoId _control = "KsLagCompGhostVisibilityTestControl";
    private static readonly EntProtoId Viewer = "AdminObserver";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsLagCompGhostVisibilityTestControl

- type: entity
  parent: BaseBullet
  id: KsLagCompGhostVisibilityTestRound

- type: entity
  id: KsLagCompGhostVisibilityTestTarget
  components:
  - type: LagCompensation
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        layer:
        - MobLayer
        mask:
        - MobMask
";

    [Test]
    public async Task GhostsAreNotSentToClients()
    {
        const int Targets = 5, Rounds = 4;

        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        var testMap = await Pair.CreateTestMap();
        EntityUid shooterUid = default;

        await Server.WaitPost(() =>
        {
            var viewerUid = SEntMan.Spawn(Viewer, new MapCoordinates(Vector2.Zero, testMap.MapId));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewerUid);
            shooterUid = SEntMan.Spawn(_control, new MapCoordinates(new Vector2(0f, -3f), testMap.MapId));

            // Beside the rounds' path, near enough to it to have been on it when they were fired.
            for (var i = 0; i < Targets; i++)
            {
                SEntMan.Spawn(_target, new MapCoordinates(new Vector2(2f, i), testMap.MapId));
            }
        });
        await RunUntilSynced();

        var ghosts = new List<NetEntity>();
        NetEntity controlNetEntity = default;
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < Rounds; i++)
            {
                var roundUid = SEntMan.Spawn(_round, new MapCoordinates(new Vector2(0f, -2f), testMap.MapId));
                SEntMan.System<SharedGunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: 1f);
                SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(roundUid, shooterUid, TimeSpan.FromMilliseconds(400));
                ghosts.AddRange(SEntMan.GetComponent<LagCompensatingProjectileComponent>(roundUid).Ghosts.Select(uid => SEntMan.GetNetEntity(uid)));
            }

            Assert.That(ghosts, Has.Count.GreaterThanOrEqualTo(Targets * Rounds), "precondition: each round has a ghost of each target");

            // Exactly where a ghost is.
            var ghostTransform = SEntMan.GetComponent<TransformComponent>(SEntMan.GetEntity(ghosts[0]));
            controlNetEntity = SEntMan.GetNetEntity(SEntMan.SpawnEntity(_control, ghostTransform.Coordinates));
        });
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
            Assert.That(ghosts, Has.All.Matches<NetEntity>(ghost => SEntMan.EntityExists(SEntMan.GetEntity(ghost))), "precondition: the ghosts are still there"));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(controlNetEntity, out _), "precondition: what is beside a ghost is sent");
            Assert.That(ghosts.Count(ghost => CEntMan.TryGetEntity(ghost, out _)), Is.Zero, "the client was sent ghosts");
        });
    }
}
