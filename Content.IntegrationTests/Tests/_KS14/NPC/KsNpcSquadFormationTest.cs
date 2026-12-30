#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Squad;
using Content.Server.NPC.HTN;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Squad self-assignment, the size cap, leader succession, and assimilation of undersized squads.
/// </summary>
public sealed class KsNpcSquadFormationTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    /// <summary>
    ///     A squad update is once a second (30 ticks) on a free-running timer: one to form squads and more to merge
    ///         undersized ones, so this allows three after the navmesh exists.
    /// </summary>
    private const int SquadUpdateTicks = 90;

    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";

    /// <summary>
    ///     Six friendly NPCs together make two squads of at most four, each with exactly one leader who is
    ///         also a member.
    /// </summary>
    [Test]
    public async Task TestFormationRespectsCapAndHasOneLeader()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        var mobUids = new List<EntityUid>();

        await Pair.Server.WaitPost(() =>
        {
            for (var x = 0; x < 6; x++)
            {
                mobUids.Add(SpawnAt(entManager, SyndicateMob, gridUid, x, 0));
            }
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var squads = GetSquads(entManager, gridUid);
            var diagnostics = DescribeSquads(entManager, squads, mobUids);

            Assert.Multiple(() =>
            {
                Assert.That(squads, Has.Count.EqualTo(2), $"six mobs should make two squads\n{diagnostics}");
                Assert.That(squads.Select(squad => squad.Comp.Members.Count).OrderBy(count => count),
                    Is.EqualTo(new[] { 2, 4 }),
                    $"squads should be sized 2 and 4\n{diagnostics}");

                foreach (var squad in squads)
                {
                    Assert.That(squad.Comp.Leader, Is.Not.Null, $"{entManager.ToPrettyString(squad.Owner)} needs a leader\n{diagnostics}");
                    Assert.That(squad.Comp.Members, Does.Contain(squad.Comp.Leader!.Value),
                        $"the leader of {entManager.ToPrettyString(squad.Owner)} counts as a member\n{diagnostics}");
                }

                foreach (var mobUid in mobUids)
                {
                    var squadUid = entManager.GetComponent<NpcSquadMemberComponent>(mobUid).Squad;
                    Assert.That(squadUid, Is.Not.Null,
                        $"{entManager.ToPrettyString(mobUid)} should have self-assigned\n{diagnostics}");

                    if (squadUid is { } assignedSquadUid)
                        Assert.That(entManager.GetComponent<NpcSquadComponent>(assignedSquadUid).Members, Does.Contain(mobUid),
                            $"{entManager.ToPrettyString(mobUid)} is not listed in its own squad {entManager.ToPrettyString(assignedSquadUid)}\n{diagnostics}");
                }
            });
        });
    }

    /// <summary>
    ///     When the leader dies, the member with the most health left takes over - not merely the next in line.
    /// </summary>
    [Test]
    public async Task TestLeaderSuccessionPicksHealthiest()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(5, 5));
        var protoManager = Pair.Server.ResolveDependency<IPrototypeManager>();
        var damageableSystem = entManager.System<DamageableSystem>();
        var mobStateSystem = entManager.System<MobStateSystem>();

        await Pair.Server.WaitPost(() =>
        {
            for (var x = 0; x < 3; x++)
            {
                SpawnAt(entManager, SyndicateMob, gridUid, x, 0);
            }
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        EntityUid leaderUid = default;
        EntityUid healthierUid = default;
        EntityUid hurtUid = default;

        await Pair.Server.WaitPost(() =>
        {
            var squad = GetSquads(entManager, gridUid).Single();
            leaderUid = squad.Comp.Leader!.Value;

            var others = squad.Comp.Members.Where(uid => uid != leaderUid).ToList();

            // Ordered so that picking the first remaining member would pick the wrong one.
            hurtUid = others[0];
            healthierUid = others[1];

            var blunt = protoManager.Index(BluntDamage);
            damageableSystem.SetDamage(hurtUid, new DamageSpecifier(blunt, 50));
            damageableSystem.SetDamage(healthierUid, new DamageSpecifier(blunt, 10));

            Assert.That(damageableSystem.GetTotalDamage(hurtUid), Is.GreaterThan(damageableSystem.GetTotalDamage(healthierUid)),
                "the setup should have hurt one member more than the other");

            mobStateSystem.ChangeMobState(leaderUid, MobState.Dead);
        });

        await Pair.Server.WaitAssertion(() =>
        {
            var squad = GetSquads(entManager, gridUid).Single();

            Assert.That(squad.Comp.Members, Does.Not.Contain(leaderUid), "a dead NPC leaves its squad");
            Assert.That(squad.Comp.Leader, Is.EqualTo(healthierUid), "the healthiest member should lead");
        });
    }

    /// <summary>
    ///     A lone NPC's squad merges into a nearby squad it can see. The same squads, just as close, stay apart with a wall
    ///         between them, and with a window, which they see through but cannot cross: a squad is one its members can get to,
    ///         not just see. Each case is on a map of its own, all three at once.
    /// </summary>
    [Test]
    public async Task TestUndersizedSquadAssimilates()
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var open = await SetUpAssimilation(barrier: null);
        var walled = await SetUpAssimilation(barrier: "WallSolid");
        var windowed = await SetUpAssimilation(barrier: "Window");

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var (gridUid, loneUid) in new[] { open, walled, windowed })
            {
                Assert.That(GetSquadSizes(gridUid), Is.EqualTo(new[] { 1, 3 }), "the lone NPC starts out of range, in its own squad");
                entManager.System<SharedTransformSystem>().SetCoordinates(loneUid, new EntityCoordinates(gridUid, new Vector2(6.5f, 0.5f)));
            }
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(GetSquadSizes(open.GridUid), Is.EqualTo(new[] { 4 }), "with nothing between them, the lone NPC should join the squad");
                Assert.That(GetSquadSizes(walled.GridUid), Is.EqualTo(new[] { 1, 3 }), "with a wall between them, they should stay apart");
                Assert.That(GetSquadSizes(windowed.GridUid), Is.EqualTo(new[] { 1, 3 }), "with a window between them, they should stay apart");
            });
        });

        int[] GetSquadSizes(EntityUid gridUid) =>
            GetSquads(entManager, gridUid).Select(squad => squad.Comp.Members.Count).OrderBy(count => count).ToArray();
    }

    /// <summary>
    ///     A member restating a threat it already knew of does not make it any fresher - members restate theirs on
    ///         every replan, which would otherwise keep an unreachable threat alive forever - while a restated
    ///         threat somewhere new, or a fresh report even at the same spot, does.
    /// </summary>
    [Test]
    public async Task TestRepeatedThreatReportDoesNotRefresh()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        var squadSystem = entManager.System<NpcSquadSystem>();
        EntityUid mobUid = default;

        await Pair.Server.WaitPost(() => mobUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0));
        await Pair.RunTicksSync(SquadUpdateTicks);

        var firstReportedAt = TimeSpan.Zero;
        await Pair.Server.WaitPost(() =>
        {
            squadSystem.ReportThreat(mobUid, new EntityCoordinates(gridUid, new Vector2(5.5f, 0.5f)));
            firstReportedAt = GetSquads(entManager, gridUid).Single().Comp.ThreatReportedAt;
        });

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var squad = GetSquads(entManager, gridUid).Single();

            squadSystem.RepeatThreat(mobUid, new EntityCoordinates(gridUid, new Vector2(5.5f, 0.5f)));
            Assert.That(squad.Comp.ThreatReportedAt, Is.EqualTo(firstReportedAt), "a restated threat must not be refreshed");

            squadSystem.ReportThreat(mobUid, new EntityCoordinates(gridUid, new Vector2(5.5f, 0.5f)));
            Assert.That(squad.Comp.ThreatReportedAt, Is.GreaterThan(firstReportedAt),
                "a fresh report - a hostile still holding its position - should refresh it, even at the same spot");
        });

        await Pair.RunTicksSync(30);

        await Pair.Server.WaitAssertion(() =>
        {
            var squad = GetSquads(entManager, gridUid).Single();
            var reportedAt = squad.Comp.ThreatReportedAt;

            squadSystem.RepeatThreat(mobUid, new EntityCoordinates(gridUid, new Vector2(9.5f, 0.5f)));
            Assert.That(squad.Comp.ThreatReportedAt, Is.GreaterThan(reportedAt), "a restated threat somewhere new should count");
        });
    }

    /// <summary>
    ///     NPCs that cannot lead never found a squad: on their own, they stay disorganised.
    /// </summary>
    [Test]
    public async Task TestFollowersAloneStayDisorganised()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        var followerUids = new List<EntityUid>();

        await Pair.Server.WaitPost(() =>
        {
            for (var x = 0; x < 3; x++)
            {
                followerUids.Add(SpawnAt(entManager, FollowerMob, gridUid, x, 0));
            }
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(GetSquads(entManager, gridUid), Is.Empty, "followers with nobody to lead them should not form a squad");
            Assert.That(followerUids.All(uid => entManager.GetComponent<NpcSquadMemberComponent>(uid).Squad == null));
        });
    }

    /// <summary>
    ///     A team put in one squad is one at once, too far apart to find each other and with a follower named first, up
    ///         to the leader's cap; and it stays one.
    /// </summary>
    [Test]
    public async Task TestATeamFormsOneSquadWhereverItStands()
    {
        const int apart = 20;
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(apart + 5, 5));
        var squadSystem = entManager.System<NpcSquadSystem>();
        var teamUids = new List<EntityUid>();
        EntityUid leaderUid = default;

        await Pair.Server.WaitAssertion(() =>
        {
            teamUids.Add(SpawnAt(entManager, FollowerMob, gridUid, apart, 0));
            leaderUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            teamUids.Add(leaderUid);

            var leaderComponent = entManager.GetComponent<NpcSquadMemberComponent>(leaderUid);
            Assert.That(leaderComponent.JoinRange, Is.LessThan(apart), "setup: they should be too far apart to find each other");
            while (teamUids.Count <= leaderComponent.MaxSquadSize)
            {
                teamUids.Add(SpawnAt(entManager, FollowerMob, gridUid, 1, 0));
            }

            squadSystem.FormSquad(teamUids);
        });

        void AssertOneSquad(string when)
        {
            var squad = GetSquads(entManager, gridUid).Single();
            Assert.That(squad.Comp.Leader, Is.EqualTo(leaderUid), $"{when}: the one that can lead should lead");
            Assert.That(squad.Comp.Members, Is.EquivalentTo(teamUids.SkipLast(1)), $"{when}: all but the one past the cap should be in it");
        }

        await Pair.Server.WaitAssertion(() => AssertOneSquad("at once"));
        await Pair.RunTicksSync(SquadUpdateTicks);
        await Pair.Server.WaitAssertion(() => AssertOneSquad("later"));
    }

    /// <summary>
    ///     A leader gathers followers into its squad; when it dies with no one left able to lead, the squad
    ///         breaks up rather than a follower taking over.
    /// </summary>
    [Test]
    public async Task TestLeaderlessSquadDisbands()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        var mobStateSystem = entManager.System<MobStateSystem>();
        EntityUid leaderUid = default;
        var followerUids = new List<EntityUid>();

        await Pair.Server.WaitPost(() =>
        {
            leaderUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            followerUids.Add(SpawnAt(entManager, FollowerMob, gridUid, 1, 0));
            followerUids.Add(SpawnAt(entManager, FollowerMob, gridUid, 2, 0));
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var squad = GetSquads(entManager, gridUid).Single();
            Assert.That(squad.Comp.Leader, Is.EqualTo(leaderUid), "only the NPC that can lead should lead");
            Assert.That(squad.Comp.Members, Has.Count.EqualTo(3), "the followers should have joined it");

            mobStateSystem.ChangeMobState(leaderUid, MobState.Dead);

            Assert.That(followerUids.All(uid => entManager.GetComponent<NpcSquadMemberComponent>(uid).Squad == null),
                "with nobody left who can lead, the squad should break up");
        });
    }

    /// <summary>
    ///     Succession only considers members that can lead, however healthy the others are.
    /// </summary>
    [Test]
    public async Task TestSuccessionSkipsFollowers()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        var protoManager = Pair.Server.ResolveDependency<IPrototypeManager>();
        var damageableSystem = entManager.System<DamageableSystem>();
        var mobStateSystem = entManager.System<MobStateSystem>();

        var leaderUids = new List<EntityUid>();
        EntityUid followerUid = default;

        await Pair.Server.WaitPost(() =>
        {
            leaderUids.Add(SpawnAt(entManager, SyndicateMob, gridUid, 0, 0));
            leaderUids.Add(SpawnAt(entManager, SyndicateMob, gridUid, 1, 0));
            followerUid = SpawnAt(entManager, FollowerMob, gridUid, 2, 0);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var squad = GetSquads(entManager, gridUid).Single();
            var leaderUid = squad.Comp.Leader!.Value;
            var otherLeaderUid = leaderUids.Single(uid => uid != leaderUid);

            // The remaining would-be leader is badly hurt; the follower is untouched.
            damageableSystem.SetDamage(otherLeaderUid, new DamageSpecifier(protoManager.Index(BluntDamage), 80));
            mobStateSystem.ChangeMobState(leaderUid, MobState.Dead);

            Assert.That(squad.Comp.Leader, Is.EqualTo(otherLeaderUid), "a follower must never take over, however healthy");
            Assert.That(squad.Comp.Members, Does.Contain(followerUid));
        });
    }

    /// <summary>
    ///     A leader's shared keys reach members with nothing at that key, and never overwrite what a member has.
    /// </summary>
    [Test]
    public async Task TestLeaderSharesBlackboardKeys()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        EntityUid leaderUid = default;
        EntityUid emptyFollowerUid = default;
        EntityUid informedFollowerUid = default;

        await Pair.Server.WaitPost(() =>
        {
            leaderUid = SpawnAt(entManager, SharingLeaderMob, gridUid, 0, 0);
            emptyFollowerUid = SpawnAt(entManager, FollowerMob, gridUid, 1, 0);
            informedFollowerUid = SpawnAt(entManager, FollowerMob, gridUid, 2, 0);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitPost(() =>
        {
            entManager.GetComponent<HTNComponent>(leaderUid).Blackboard.SetValue(SharedKey, "from the leader");
            entManager.GetComponent<HTNComponent>(informedFollowerUid).Blackboard.SetValue(SharedKey, "its own");
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(GetSquads(entManager, gridUid).Single().Comp.Leader, Is.EqualTo(leaderUid));
            Assert.Multiple(() =>
            {
                Assert.That(entManager.GetComponent<HTNComponent>(emptyFollowerUid).Blackboard.GetValue<string>(SharedKey),
                    Is.EqualTo("from the leader"), "a member with nothing at the key should get the leader value");
                Assert.That(entManager.GetComponent<HTNComponent>(informedFollowerUid).Blackboard.GetValue<string>(SharedKey),
                    Is.EqualTo("its own"), "a member value must not be overwritten");
            });

            // The member deals with it and drops it.
            entManager.GetComponent<HTNComponent>(emptyFollowerUid).Blackboard.Remove<string>(SharedKey);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var followerBlackboard = entManager.GetComponent<HTNComponent>(emptyFollowerUid).Blackboard;
            Assert.That(followerBlackboard.ContainsKey(SharedKey), Is.False,
                "a value the member was already given, and dropped, must not be handed back");

            entManager.GetComponent<HTNComponent>(leaderUid).Blackboard.SetValue(SharedKey, "news");
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(entManager.GetComponent<HTNComponent>(emptyFollowerUid).Blackboard.GetValue<string>(SharedKey),
                Is.EqualTo("news"), "a new value from the leader should be handed down");

            // The leader drops it too, then later learns the very same thing again.
            entManager.GetComponent<HTNComponent>(emptyFollowerUid).Blackboard.Remove<string>(SharedKey);
            entManager.GetComponent<HTNComponent>(leaderUid).Blackboard.Remove<string>(SharedKey);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);
        await Pair.Server.WaitPost(() => entManager.GetComponent<HTNComponent>(leaderUid).Blackboard.SetValue(SharedKey, "news"));
        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
            Assert.That(entManager.GetComponent<HTNComponent>(emptyFollowerUid).Blackboard.GetValue<string>(SharedKey),
                Is.EqualTo("news"), "once the leader has dropped a value, the same value coming back is news again"));
    }

    /// <summary>
    ///     What a member dropped is remembered per leader: a new leader sharing the same value hands it down again,
    ///         since the member has no way of knowing the new leader's value is the one it already dealt with.
    /// </summary>
    [Test]
    public async Task TestNewLeaderSharesWhatOldOneDid()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(10, 5));
        EntityUid firstLeaderUid = default;
        EntityUid secondLeaderUid = default;
        EntityUid followerUid = default;

        await Pair.Server.WaitPost(() =>
        {
            firstLeaderUid = SpawnAt(entManager, SharingLeaderMob, gridUid, 0, 0);
            secondLeaderUid = SpawnAt(entManager, SharingLeaderMob, gridUid, 1, 0);
            followerUid = SpawnAt(entManager, FollowerMob, gridUid, 2, 0);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitPost(() =>
        {
            // Whichever of the two founded the squad leads it.
            if (GetSquads(entManager, gridUid).Single().Comp.Leader == secondLeaderUid)
                (firstLeaderUid, secondLeaderUid) = (secondLeaderUid, firstLeaderUid);

            entManager.GetComponent<HTNComponent>(firstLeaderUid).Blackboard.SetValue(SharedKey, "the same news");
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitPost(() =>
        {
            Assert.That(entManager.GetComponent<HTNComponent>(followerUid).Blackboard.GetValue<string>(SharedKey),
                Is.EqualTo("the same news"), "the first leader should hand its value down");

            // The follower deals with it and drops it; the second leader has heard the same thing.
            entManager.GetComponent<HTNComponent>(followerUid).Blackboard.Remove<string>(SharedKey);
            entManager.GetComponent<HTNComponent>(secondLeaderUid).Blackboard.SetValue(SharedKey, "the same news");
            entManager.DeleteEntity(firstLeaderUid);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(GetSquads(entManager, gridUid).Single().Comp.Leader, Is.EqualTo(secondLeaderUid));
            Assert.That(entManager.GetComponent<HTNComponent>(followerUid).Blackboard.GetValue<string>(SharedKey),
                Is.EqualTo("the same news"), "a new leader's value should be handed down, even one the old leader shared");
        });
    }

    /// <summary>
    ///     Hostile factions standing together never share a squad.
    /// </summary>
    [Test]
    public async Task TestHostileFactionsNeverShareSquad()
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(5, 5));

        await Pair.Server.WaitPost(() =>
        {
            SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            SpawnAt(entManager, NanoTrasenMob, gridUid, 1, 0);
            SpawnAt(entManager, SyndicateMob, gridUid, 2, 0);
            SpawnAt(entManager, NanoTrasenMob, gridUid, 3, 0);
        });

        await Pair.RunTicksSync(SquadUpdateTicks);

        await Pair.Server.WaitAssertion(() =>
        {
            var squads = GetSquads(entManager, gridUid);
            Assert.That(squads, Has.Count.EqualTo(2));

            foreach (var squad in squads)
            {
                var prototypes = squad.Comp.Members
                    .Select(uid => entManager.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID)
                    .Distinct()
                    .ToList();

                Assert.That(prototypes, Has.Count.EqualTo(1), "a squad mixed hostile factions");
            }
        });
    }

    /// <summary>
    ///     Three NPCs together and a lone one far off, on a grid of their own, optionally with a <paramref name="barrier"/> -
    ///         a wall, a window - all the way across just past the three.
    /// </summary>
    private async Task<(EntityUid GridUid, EntityUid LoneUid)> SetUpAssimilation(string? barrier)
    {
        var (entManager, gridUid) = await SetUpGrid(new Vector2i(-5, -5), new Vector2i(40, 5));
        EntityUid loneUid = default;

        await Pair.Server.WaitPost(() =>
        {
            for (var x = 0; x < 3; x++)
            {
                SpawnAt(entManager, SyndicateMob, gridUid, x, 0);
            }

            loneUid = SpawnAt(entManager, SyndicateMob, gridUid, 35, 0);

            if (barrier == null)
                return;

            for (var y = -5; y <= 5; y++)
            {
                SpawnAt(entManager, barrier, gridUid, 4, y);
            }
        });

        return (gridUid, loneUid);
    }

    /// <summary>
    ///     One line per squad (leader and members) and per mob (its squad, or null), plus the current tick, for
    ///         assertion messages.
    /// </summary>
    private string DescribeSquads(IEntityManager entManager, List<Entity<NpcSquadComponent>> squads, List<EntityUid> mobUids)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"tick {Pair.Server.Timing.CurTick}, {squads.Count} squad(s):");

        foreach (var squad in squads)
        {
            var leader = squad.Comp.Leader is { } leaderUid ? entManager.ToPrettyString(leaderUid).ToString() : "null";
            var members = string.Join(", ", squad.Comp.Members.Select(uid => entManager.ToPrettyString(uid).ToString()));
            builder.AppendLine($"  {entManager.ToPrettyString(squad.Owner)} leader {leader}, {squad.Comp.Members.Count} member(s): {members}");
        }

        foreach (var mobUid in mobUids)
        {
            var squadUid = entManager.GetComponent<NpcSquadMemberComponent>(mobUid).Squad;
            builder.AppendLine($"  {entManager.ToPrettyString(mobUid)} -> {(squadUid is { } uid ? entManager.ToPrettyString(uid).ToString() : "null")}");
        }

        return builder.ToString();
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpGrid(Vector2i min, Vector2i max)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;
        });

        // Joining a squad needs a walk to it, which needs the navmesh. A squad update before it exists has every NPC
        //      found its own squad, and those only merge pairwise over later updates, so how many squads a test ends up
        //      with would depend on where the free-running squad timer happened to fall.
        await WaitForNavmesh(Pair, gridUid, min, max);

        return (entManager, gridUid);
    }

    /// <summary>
    ///     Every live squad led from this test's grid. Pooled pairs are reused between tests, so squads from
    ///         earlier tests may still exist on other maps. An emptied squad is only queued for deletion, so it
    ///         is skipped here.
    /// </summary>
    private static List<Entity<NpcSquadComponent>> GetSquads(IEntityManager entManager, EntityUid gridUid)
    {
        var squads = new List<Entity<NpcSquadComponent>>();
        var squadEnumerator = entManager.EntityQueryEnumerator<NpcSquadComponent>();

        while (squadEnumerator.MoveNext(out var squadUid, out var squadComponent))
        {
            if (squadComponent.Members.Count > 0 &&
                squadComponent.Leader is { } leaderUid &&
                entManager.GetComponent<TransformComponent>(leaderUid).GridUid == gridUid)
                squads.Add((squadUid, squadComponent));
        }

        return squads;
    }
}
