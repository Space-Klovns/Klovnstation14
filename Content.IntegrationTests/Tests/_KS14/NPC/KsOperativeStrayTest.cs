#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server.NPC.HTN;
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
}
