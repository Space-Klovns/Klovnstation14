#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.NPC;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A member of a squad far from a fight it cannot see, with a wall between: it should come to the others, and
///         once the fight is over, the squad should be back together.
/// </summary>
[TestFixture]
public sealed class KsOperativeStrayTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";

    private static void KeepLoaded(IEntityManager entManager, EntityUid mobUid)
    {
        var handsSystem = entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
        if (!handsSystem.TryGetHeldItem(mobUid, "right", out var gunUid) ||
            !entManager.System<SharedContainerSystem>().TryGetContainer(gunUid.Value, "gun_magazine", out var magazineContainer) ||
            magazineContainer.ContainedEntities.Count == 0)
            return;

        var magazineUid = magazineContainer.ContainedEntities[0];
        var ballisticComponent = entManager.GetComponent<Content.Shared.Weapons.Ranged.Components.BallisticAmmoProviderComponent>(magazineUid);
        entManager.System<Content.Shared.Weapons.Ranged.Systems.SharedGunSystem>().SetBallisticUnspawned((magazineUid, ballisticComponent), ballisticComponent.Capacity);
    }

    [Test]
    public async Task TestAStrayComesToTheFightAndTheSquadClosesUpAfter()
    {
        if (!Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var map = await Pair.CreateTestMap();
        var operatives = new List<EntityUid>();
        EntityUid gridUid = default, hostileUid = default, strayUid = default, leaderUid = default;
        var log = new StringBuilder();

        await Server.WaitPost(() =>
        {
            entManager.System<NpcSquadTacticsSystem>().UpdatesPaused = false; // a test before this one on this server may have paused them
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-14, -12), new Vector2i(14, 12)).Owner;
            GiveGravity(entManager, gridUid);

            // Walled in all round, so that nobody dives or is flung off the edge into space.
            for (var x = -14; x <= 14; x++)
            {
                SpawnAt(entManager, "WallSolid", gridUid, x, -12);
                SpawnAt(entManager, "WallSolid", gridUid, x, 12);
            }

            for (var y = -11; y <= 11; y++)
            {
                SpawnAt(entManager, "WallSolid", gridUid, -14, y);
                SpawnAt(entManager, "WallSolid", gridUid, 14, y);
            }

            // A wall down the middle, open at the top: the way round is long.
            for (var y = -11; y <= 6; y++)
                SpawnAt(entManager, "WallSolid", gridUid, 0, y);

            for (var y = -1; y <= 2; y++)
                SpawnAt(entManager, "KsRandomHumanoidSpawnerOperativeRedacted", gridUid, -4, y);

            hostileUid = SpawnAt(entManager, "KsSquadTestMobSyndicate", gridUid, 8, -8);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid);
        });

        await Pair.RunTicksSync(240); // for a squad to form

        await Server.WaitPost(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapID != map.MapId || uid == hostileUid)
                    continue;

                operatives.Add(uid);
                entManager.RemoveComponent<Content.Server._KS14.NPC.Grenades.NpcGrenadeThrowerComponent>(uid); // blasts fling godmode mobs off the grid
                entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(uid);
            }

            Assert.That(operatives, Has.Count.EqualTo(4));
            Assert.That(entManager.System<NpcSquadSystem>().TryGetSquad(operatives[0], out var squad) && squad.Value.Comp.Leader != null, "needs a squad with a leader");
            entManager.System<NpcSquadSystem>().TryGetSquad(operatives[0], out squad);
            leaderUid = squad!.Value.Comp.Leader!.Value;

            // Three at the fight, in sight of the hostile; the fourth far off on the other side of the wall, out of sight.
            var fighters = operatives.Where(uid => uid != leaderUid).Take(2).Append(leaderUid).ToList();
            strayUid = operatives.First(uid => !fighters.Contains(uid));
            for (var i = 0; i < fighters.Count; i++)
                transformSystem.SetCoordinates(fighters[i], new EntityCoordinates(gridUid, new Vector2(3.5f, -7.5f - i)));

            // Deaf to the squad's callouts and not answering them: one that was busy when they were made (they only count for a
            //      moment), or never took them in. Reflection, as the fields are the squad systems' to write.
            typeof(NpcSquadMemberComponent).GetField(nameof(NpcSquadMemberComponent.RespondsToCallouts))!
                .SetValue(entManager.GetComponent<NpcSquadMemberComponent>(strayUid), false);
            typeof(Content.Server._KS14.NPC.Perception.NpcPerceptionComponent).GetField(nameof(Content.Server._KS14.NPC.Perception.NpcPerceptionComponent.HearsCallouts))!
                .SetValue(entManager.GetComponent<Content.Server._KS14.NPC.Perception.NpcPerceptionComponent>(strayUid), false);

            transformSystem.SetCoordinates(strayUid, new EntityCoordinates(gridUid, new Vector2(-12.5f, -8.5f)));
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(9.5f, -8.5f)));
        });

        var strayStart = new Vector2(-12.5f, -8.5f);
        float Distance(EntityUid a, EntityUid b) => (transformSystem.GetWorldPosition(a) - transformSystem.GetWorldPosition(b)).Length();

        // The fight: the far one should be on its way within 10s.
        var movedAt10 = 0f;
        for (var tick = 0; tick < 600; tick += 15)
        {
            await Pair.RunTicksSync(15);
            await Server.WaitPost(() =>
            {
                foreach (var uid in operatives)
                    KeepLoaded(entManager, uid);

                var order = entManager.TryGetComponent<Content.Server._KS14.NPC.Squad.Tactics.Orders.NpcOrderComponent>(strayUid, out var orderComponent) && orderComponent.Order is { } o ? o.Kind.ToString() : "-";
                var htn = entManager.GetComponent<HTNComponent>(strayUid);
                log.AppendLine($"fight +{tick}: stray {transformSystem.GetWorldPosition(strayUid):0.0} order={order} plan=[{(htn.Plan == null ? "" : string.Join(",", htn.Plan.BranchTraversalRecord))}] {htn.Plan?.CurrentOperator.GetType().Name} toLeader={Distance(strayUid, leaderUid):0.0}");
                movedAt10 = (transformSystem.GetWorldPosition(strayUid) - strayStart).Length();
            });
        }

        TestContext.Out.WriteLine(log.ToString());
        Assert.That(movedAt10, Is.GreaterThan(5f), "the far member should be coming to the fight within 10s, not standing where it was");

        // The fight over: everyone back with the leader.
        await Server.WaitPost(() => entManager.DeleteEntity(hostileUid));
        log.Clear();
        float far = 0;
        var regroupDistance = 8f;
        for (var tick = 0; tick < 1800; tick += 30)
        {
            await Pair.RunTicksSync(30);
            await Server.WaitPost(() =>
            {
                far = operatives.Where(uid => uid != leaderUid).Max(uid => Distance(uid, leaderUid));
                var members = string.Join(" ", operatives.Select(uid =>
                {
                    var kind = entManager.TryGetComponent<Content.Server._KS14.NPC.Squad.Tactics.Orders.NpcOrderComponent>(uid, out var oc) && oc.Order is { } o ? o.Kind.ToString() : "-";
                    return $"{(uid == leaderUid ? "L" : uid == strayUid ? "S" : "m")}{transformSystem.GetWorldPosition(uid):0}/{kind}";
                }));
                log.AppendLine($"after +{tick}: farthest {far:0.0} {members}");
            });

            if (far <= regroupDistance)
                break;
        }

        TestContext.Out.WriteLine(log.ToString());
        Assert.That(far, Is.LessThanOrEqualTo(regroupDistance), "the squad should close up on its leader within 30s of the fight ending");
    }

    /// <summary>
    ///     A member too far from every way into a room its squad hunts in to be given one still comes along, rather than staying
    ///         where it was: after a noise nobody saw the cause of, or a hostile only the others saw; and with a room too
    ///         small to hold any spot to cover it from, as well as one with plenty.
    /// </summary>
    [Test]
    public async Task TestAMemberTooFarToStackUpComesAlongOnTheHunt([Values] bool lostHostile, [Values] bool closet)
    {
        if (!Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var tacticsSystem = entManager.System<NpcSquadTacticsSystem>();
        var squadSystem = entManager.System<NpcSquadSystem>();
        var map = await Pair.CreateTestMap();
        var min = new Vector2i(-42, -4);
        var max = new Vector2i(10, 9);
        EntityUid gridUid = default, squadUid = default, nearUid = default, farUid = default;

        // The room's west wall is at -1, with the door at 2. The closet is a tile wide.
        var roomEast = closet ? 1 : 7;
        var roomNorth = closet ? 4 : 6;
        var roomSouth = closet ? 1 : -1;
        var threat = new Vector2(closet ? 0.5f : 3.5f, 2.5f);

        await Server.WaitPost(() =>
        {
            tacticsSystem.UpdatesPaused = false; // a test before this one on this server may have paused them
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;
            GiveGravity(entManager, gridUid);

            for (var x = min.X; x <= max.X; x++)
            {
                for (var y = min.Y; y <= max.Y; y++)
                {
                    var edge = x == min.X || x == max.X || y == min.Y || y == max.Y;
                    var roomWall = x >= -1 && x <= roomEast && y >= roomSouth && y <= roomNorth && (x == -1 || x == roomEast || y == roomSouth || y == roomNorth);

                    if (x == -1 && y == 2)
                        SpawnPoweredDoorAt(entManager, "Airlock", gridUid, x, y);
                    else if (edge || roomWall)
                        SpawnAt(entManager, "WallSolid", gridUid, x, y);
                }
            }

            for (var i = 0; i < 2; i++)
                SpawnAt(entManager, "KsRandomHumanoidSpawnerOperativeRedacted", gridUid, -5, 2 + i);
        });

        await Pair.RunTicksSync(240); // for a squad to form
        await WaitForNavmeshSettled(Pair, gridUid);

        var farStart = new Vector2(-37.5f, 2.5f);

        await Server.WaitPost(() =>
        {
            var members = new List<EntityUid>();
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapID == map.MapId)
                    members.Add(uid);
            }

            Assert.That(members, Has.Count.EqualTo(2));
            Assert.That(squadSystem.TryGetSquad(members[0], out var squad) && squad.Value.Comp.Leader != null, "needs a squad with a leader");
            squadSystem.TryGetSquad(members[0], out squad);
            squadUid = squad!.Value.Owner;
            farUid = members.First(uid => uid != squad.Value.Comp.Leader);
            nearUid = members.First(uid => uid != farUid);

            transformSystem.SetCoordinates(nearUid, new EntityCoordinates(gridUid, new Vector2(-4.5f, 2.5f)));
            transformSystem.SetCoordinates(farUid, new EntityCoordinates(gridUid, farStart));

            // Rooted to the spot, so that stacking up and going in both last as long as they can.
            entManager.System<Content.Shared.Movement.Systems.MovementSpeedModifierSystem>().ChangeBaseSpeed(nearUid, 0f, 0f, 1f);

            var threatCoordinates = new EntityCoordinates(gridUid, threat);
            if (!lostHostile)
            {
                entManager.System<NpcSensorSystem>().AddEffect(nearUid, NpcSensorSystem.DisturbanceCoordinatesSensorKey, threatCoordinates);
                return;
            }

            // Only the near one saw it, a moment ago. The hostile itself is long gone, shut away beyond the room.
            var hostileUid = SpawnAt(entManager, "KsSquadTestMobSyndicate", gridUid, 9, 8);
            var now = Server.Timing.CurTime;
            squadSystem.ReportContact(nearUid, threatCoordinates); // as perception does for a sighting
            entManager.System<NpcPerceptionSystem>().SetContact(nearUid, hostileUid, new NpcContact(NpcContactState.Lost,
                now, now, now, threatCoordinates, default, null, Reacted: true, ReactAt: now));
        });

        // Until the squad is done stacking up and going in. From then on everyone is given somewhere to search anyway.
        var log = new StringBuilder();
        var stacked = false;
        var over = false;
        var progress = 0f;
        var expectedProgress = 0f;

        for (var tick = 0; tick < 1800 && !over; tick += 15)
        {
            await Pair.RunTicksSync(15);
            await Server.WaitPost(() =>
            {
                var hunt = tacticsSystem.GetHunt(squadUid);
                progress = transformSystem.GetWorldPosition(farUid).X - transformSystem.GetWorldPosition(gridUid).X - farStart.X;
                log.AppendLine($"+{tick}: {hunt?.Phase.ToString() ?? "no hunt"}, {progress:0.0} tiles nearer");

                if (hunt?.Phase is NpcHuntPhase.Stage or NpcHuntPhase.Entry)
                {
                    Assert.That(hunt.StagedMembers.Keys, Is.EquivalentTo(new[] { nearUid }), "the test needs the far member out of reach of the door");
                    stacked = true;

                    // A third of what it can cover in that time: it has to notice, and set off.
                    var speed = entManager.GetComponent<Content.Shared.Movement.Components.MovementSpeedModifierComponent>(farUid).CurrentSprintSpeed;
                    expectedProgress = speed * (float)(hunt.Settings.StageTimeout + hunt.Settings.EntryTimeout).TotalSeconds / 3f;
                    return;
                }

                over = stacked;
            });
        }

        TestContext.Out.WriteLine(log.ToString());
        Assert.That(over, "the squad should have stacked up on the room, and gone in");
        Assert.That(progress, Is.GreaterThan(expectedProgress), $"the far member should come up behind the rest while they stack up, not stay behind:\n{log}");
    }
}
