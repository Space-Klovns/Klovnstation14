#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A squad hunting someone it only turned on for what it did stops the moment that has worn off for all of them, and not
///         before. Perception and the tactics are both driven by hand.
/// </summary>
[TestFixture]
[TestOf(typeof(NpcHuntSystem))]
public sealed class KsNpcHuntInterestTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    /// <summary>
    ///     Nobody's enemy, until it does something.
    /// </summary>
    private const string BystanderMob = "KsHuntInterestTestBystander";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: {BystanderMob}
  components:
  - type: Physics
    bodyType: KinematicController
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      100: Critical
      200: Dead
  - type: Damageable
    damageContainer: Biological
";

    [Test]
    public async Task TheHuntEndsOnceNobodyIsAfterItAnyMore()
    {
        var scene = await SetUp();

        await Server.WaitAssertion(() =>
        {
            var (first, second) = (scene.MemberUids[0], scene.MemberUids[1]);
            scene.FactionSystem.AggroEntity(first, scene.TargetUid);
            scene.FactionSystem.AggroEntity(second, scene.TargetUid);
            Lose(scene, first, scene.TargetUid, age: 1f);
            Lose(scene, second, scene.TargetUid, age: 1f);
            scene.SquadSystem.ReportThreat(first, scene.SpotCoordinates);

            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the test needs a hunt");
            Assert.That(AnyoneHasOrder(scene), "the test needs the hunt to order them about");

            scene.FactionSystem.DeAggroEntity(first, scene.TargetUid);
            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the hunt ended with one of them still after it");

            scene.FactionSystem.DeAggroEntity(second, scene.TargetUid);
            Assert.That(UpdateAndGetTarget(scene), Is.Null, "the hunt went on with nobody after it any more");

            using var scope = Assert.EnterMultipleScope();
            Assert.That(AnyoneHasOrder(scene), Is.False, "the hunt's orders outlived it");
            Assert.That(scene.PerceptionSystem.TryGetContact(first, scene.TargetUid, out _), Is.False, "it is still looked for");
            Assert.That(scene.EntManager.GetComponent<NpcSquadComponent>(scene.SquadUid).ThreatCoordinates, Is.Null, "the squad still makes ready for it");
        });
    }

    /// <summary>
    ///     Having been told of it by the one that was after it is no reason to carry on. The one that was after it being dead is
    ///         no reason to stop, though: what it had against it ends in its own time.
    /// </summary>
    [Test]
    public async Task BeingToldOfItIsNoReasonToGoOn([Values] bool spotterDies)
    {
        var scene = await SetUp();

        await Server.WaitAssertion(() =>
        {
            var (spotter, told) = (scene.MemberUids[0], scene.MemberUids[1]);
            scene.FactionSystem.AggroEntity(spotter, scene.TargetUid);
            Lose(scene, spotter, scene.TargetUid, age: 1f);
            scene.PerceptionSystem.SetContact(told, scene.TargetUid, MakeContact(scene, age: 1f) with { State = NpcContactState.Reported, Reacted = false });
            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the test needs a hunt");

            if (spotterDies)
                scene.EntManager.System<MobStateSystem>().ChangeMobState(spotter, MobState.Dead);

            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the hunt ended before the spotter's quarrel did");

            scene.FactionSystem.DeAggroEntity(spotter, scene.TargetUid);

            Assert.That(UpdateAndGetTarget(scene), Is.Null, "the hunt went on over what a squadmate had said");
            Assert.That(scene.PerceptionSystem.TryGetContact(told, scene.TargetUid, out _), Is.False, "the one told of it still goes by that");
        });
    }

    /// <summary>
    ///     Another hostile they lost is hunted from then on, in the same update.
    /// </summary>
    [Test]
    public async Task AnotherLostHostileIsHuntedInstead()
    {
        var scene = await SetUp();

        await Server.WaitAssertion(() =>
        {
            var first = scene.MemberUids[0];
            var enemyUid = SpawnAt(scene.EntManager, NanoTrasenMob, scene.GridUid, 6, 6);
            scene.FactionSystem.AggroEntity(first, scene.TargetUid);
            Lose(scene, first, scene.TargetUid, age: 1f);
            Lose(scene, scene.MemberUids[1], enemyUid, age: 2f);
            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the test needs it to hunt the last one lost");

            scene.FactionSystem.DeAggroEntity(first, scene.TargetUid);

            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(enemyUid), "the hunt for an enemy they had lost as well was dropped, or never begun");
        });
    }

    /// <summary>
    ///     A member it shot at, that has never turned on it as such, knows it for a danger all the same.
    /// </summary>
    [Test]
    public async Task HavingShotAtSomebodyElseKeepsTheHuntOn()
    {
        var scene = await SetUp();

        await Server.WaitAssertion(() =>
        {
            var (first, shotAt) = (scene.MemberUids[0], scene.MemberUids[1]);
            scene.FactionSystem.AggroEntity(first, scene.TargetUid);
            Lose(scene, first, scene.TargetUid, age: 1f);
            var contact = MakeContact(scene, age: 2f);
            scene.PerceptionSystem.SetContact(shotAt, scene.TargetUid, contact with { RevealedUntil = contact.LastSeen });
            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the test needs a hunt");

            scene.FactionSystem.DeAggroEntity(first, scene.TargetUid);

            Assert.That(UpdateAndGetTarget(scene), Is.EqualTo(scene.TargetUid), "the hunt ended though it had shot at one of them");
        });
    }

    private static EntityUid? UpdateAndGetTarget(Scene scene)
    {
        scene.TacticsSystem.UpdateNow();
        return scene.TacticsSystem.GetHunt(scene.SquadUid)?.TargetUid;
    }

    private static bool AnyoneHasOrder(Scene scene)
    {
        return scene.MemberUids.Any(memberUid =>
            scene.EntManager.TryGetComponent<NpcOrderComponent>(memberUid, out var orderComponent) && orderComponent.Order != null);
    }

    private void Lose(Scene scene, EntityUid memberUid, EntityUid targetUid, float age)
    {
        scene.PerceptionSystem.SetContact(memberUid, targetUid, MakeContact(scene, age));
    }

    private NpcContact MakeContact(Scene scene, float age)
    {
        var lastSeen = SGameTiming.CurTime - System.TimeSpan.FromSeconds(age);
        return new NpcContact(NpcContactState.Lost,
            FirstSeen: lastSeen,
            LastSeen: lastSeen,
            LastConspicuous: lastSeen,
            scene.SpotCoordinates,
            LastKnownVelocity: default,
            ContainerUid: null,
            Reacted: true);
    }

    private async Task<Scene> SetUp()
    {
        var tacticsSystem = SEntMan.System<NpcSquadTacticsSystem>();
        var squadSystem = SEntMan.System<NpcSquadSystem>();
        var map = await Pair.CreateTestMap();
        var memberUids = new List<EntityUid>();
        EntityUid gridUid = default, targetUid = default, squadUid = default;

        await Server.WaitPost(() =>
        {
            tacticsSystem.UpdatesPaused = true;
            gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, new Vector2i(-8, -8), new Vector2i(8, 8)).Owner;
            memberUids.Add(SpawnAt(SEntMan, SyndicateMob, gridUid, -3, 1));
            memberUids.Add(SpawnAt(SEntMan, SyndicateMob, gridUid, -3, -1));
            targetUid = SEntMan.SpawnEntity(BystanderMob, new EntityCoordinates(gridUid, new Vector2(0.5f, 40.5f)));
        });

        await PoolManager.WaitUntil(Server,
            () => memberUids.Select(memberUid => squadSystem.GetSquadOrSelf(memberUid)).Distinct().Count() == 1,
            maxTicks: 1200);

        await Server.WaitAssertion(() =>
        {
            squadUid = squadSystem.GetSquadOrSelf(memberUids[0]);
            Assert.That(SEntMan.HasComponent<NpcSquadComponent>(squadUid), "the test needs them in one squad");
        });

        return new Scene(SEntMan,
            tacticsSystem,
            SEntMan.System<NpcPerceptionSystem>(),
            SEntMan.System<NpcFactionSystem>(),
            squadSystem,
            gridUid,
            squadUid,
            memberUids,
            targetUid,
            new EntityCoordinates(gridUid, new Vector2(4.5f, 0.5f)));
    }

    private sealed record Scene(
        IEntityManager EntManager,
        NpcSquadTacticsSystem TacticsSystem,
        NpcPerceptionSystem PerceptionSystem,
        NpcFactionSystem FactionSystem,
        NpcSquadSystem SquadSystem,
        EntityUid GridUid,
        EntityUid SquadUid,
        List<EntityUid> MemberUids,
        EntityUid TargetUid,
        EntityCoordinates SpotCoordinates);
}
