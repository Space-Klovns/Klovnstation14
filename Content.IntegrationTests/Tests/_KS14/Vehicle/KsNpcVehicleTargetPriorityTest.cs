#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Queries.Considerations;
using Content.Server.NPC;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;
using static Content.IntegrationTests.Tests._KS14.Vehicle.KsNpcVehicleTestPrototypes;

namespace Content.IntegrationTests.Tests._KS14.Vehicle;

/// <summary>
///     NPCs go for a hostile driven vehicle before a live target: a hull's health counts by the damage that destroys it,
///         not as nothing for having no mob thresholds, and operatives rank vehicles first.
/// </summary>
[TestOf(typeof(KsTargetHealthCon))]
public sealed class KsNpcVehicleTargetPriorityTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";

    // The private module's operative gun query: run only where it is present.
    // A file only the private module has: its presence says the module is checked out.
    private static readonly ResPath ModuleSentinel = new("/Audio/_KsModule/LobbyMusic/melcom-cyberpunk.ogg");

    private readonly ProtoId<UtilityQueryPrototype> _operativeGunTargets = "KsOperativeNearbyGunTargets";

    // Only in this test's [TestPrototypes], so an instance field: the linter checks static ones only.
    private readonly EntProtoId _hull = "KsNpcVehicleTargetPriorityTestHull";

    [TestPrototypes]
    private const string Prototypes = @"
# The test vehicle, destroyed at a damage, as a crew vehicle's hull is.
- type: entity
  parent: KsNpcVehicleTestVehicle
  id: KsNpcVehicleTargetPriorityTestHull
  components:
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 400
      behaviors:
      - !type:DoActsBehavior
        acts: [ Destruction ]
";

    private async Task<(EntityUid Owner, EntityUid Hull, EntityUid Mob)> SetUpScene()
    {
        var map = await Pair.CreateTestMap();
        EntityUid ownerUid = default, hullUid = default, mobUid = default;

        await Server.WaitPost(() =>
        {
            var gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-8, -8), new Vector2i(8, 8)).Owner;
            ownerUid = SpawnAt(SEntMan, LonerMob, gridUid, 0, 0);
            // The mob much nearer: what the hull is has to outweigh that.
            hullUid = SpawnAt(SEntMan, _hull, gridUid, 6, 0);
            mobUid = SpawnAt(SEntMan, NanoTrasenMob, gridUid, -2, 0);

            var driverUid = SEntMan.SpawnEntity(DriverNanoTrasen, MapCoordinates.Nullspace);
            Assert.That(SEntMan.System<VehicleSystem>().TrySetOperator((hullUid, SEntMan.GetComponent<VehicleComponent>(hullUid)), driverUid),
                Is.True, "precondition: driven by a hostile");
        });

        await Pair.RunTicksSync(5);
        return (ownerUid, hullUid, mobUid);
    }

    /// <summary>
    ///     Mechanism: a hull unhurt scores 1, as an unhurt mob does, and half way to the damage that destroys it, a half.
    /// </summary>
    [Test]
    public async Task TestHealthOfAThingThatIsNotAMob()
    {
        var (ownerUid, hullUid, mobUid) = await SetUpScene();

        await Server.WaitAssertion(() =>
        {
            var consideration = new KsTargetHealthCon();
            SEntMan.EntitySysManager.DependencyCollection.InjectDependencies(consideration);
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, ownerUid);

            Assert.That(consideration.GetScore(blackboard, ownerUid, mobUid), Is.EqualTo(1f).Within(0.001f), "precondition: an unhurt mob");
            Assert.That(consideration.GetScore(blackboard, ownerUid, hullUid), Is.EqualTo(1f).Within(0.001f), "an unhurt hull counts the same");

            var destroyedAt = SEntMan.System<Content.Server.Destructible.DestructibleSystem>().DestroyedAt(hullUid);
            var damage = new DamageSpecifier(SProtoMan.Index(BluntDamage), destroyedAt / 2);
            SEntMan.System<DamageableSystem>().SetDamage(hullUid, damage);
            Assert.That(consideration.GetScore(blackboard, ownerUid, hullUid), Is.EqualTo(0.5f).Within(0.01f), "half way to destroyed");
        });
    }

    /// <summary>
    ///     Content: an operative, not a Field Commander unit, ranks a hostile driven hull above a hostile mob a third as far off.
    /// </summary>
    [Test]
    public async Task TestOperativeShootsTheHullFirst()
    {
        // Skip only where the private module is absent; with it present, a missing id is a failure.
        if (!Server.Resolve<IResourceManager>().ContentFileExists(ModuleSentinel))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        Assert.That(SProtoMan.HasIndex(_operativeGunTargets), Is.True, "the _KsModule is present, so its operative query must exist");

        var (ownerUid, hullUid, mobUid) = await SetUpScene();

        await Server.WaitAssertion(() =>
        {
            var perceptionSystem = SEntMan.System<NpcPerceptionSystem>();
            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            foreach (var targetUid in new[] { hullUid, mobUid })
            {
                perceptionSystem.SetContact(ownerUid, targetUid, new NpcContact(NpcContactState.Visible,
                    now, now, now, SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates, default, null, Reacted: true));
            }

            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, ownerUid);
            var scores = SEntMan.System<NPCUtilitySystem>().GetEntities(blackboard, _operativeGunTargets, bestOnly: false).Entities;

            var mobScore = scores.GetValueOrDefault(mobUid);
            Assert.That(mobScore, Is.GreaterThan(0f), "precondition: a hostile mob is a target");
            // Scores are each consideration's Nth root multiplied together (NPCUtilitySystem.GetAdjustedScore), so only the
            //      order means anything.
            Assert.That(scores.GetValueOrDefault(hullUid), Is.GreaterThan(mobScore), "the hull should come before a mob three times nearer");
        });
    }
}
