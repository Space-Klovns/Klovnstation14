#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.Atmos.Components;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.NPC;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Access;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Prying.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

public sealed class KsProbeTurretTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static IEnumerable<EntityUid> Contained(IEntityManager em, EntityUid uid)
    {
        if (!em.TryGetComponent<ContainerManagerComponent>(uid, out var c))
            yield break;
        foreach (var con in c.Containers.Values)
            foreach (var i in con.ContainedEntities)
            {
                yield return i;
                foreach (var d in Contained(em, i))
                    yield return d;
            }
    }

    // turret, stuck (no access, no tools), seconds until the attacker, squad size
    [Test, Combinatorial]
    public async Task Probe([Values(true)] bool turret, [Values("access", "open")] string mode, [Values(-1, 2, 15)] int attackAt, [Values(4)] int size, [Values(0, 1, 2)] int rep)
    {
        if (attackAt < 0 && !turret)
            Assert.Ignore();
        var em = Server.EntMan;
        var td = Server.ResolveDependency<ITileDefinitionManager>();
        var xf = em.System<SharedTransformSystem>();
        var perc = em.System<NpcPerceptionSystem>();
        var lof = em.System<NpcLineOfFireSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid grid = default, door = default, turretUid = default, attacker = default;
        var log = new StringWriter();
        await Server.WaitPost(() =>
        {
            em.System<NpcSquadTacticsSystem>().UpdatesPaused = false;
            grid = MakeGrid(em, td, map.MapId, map.Grid, new Vector2i(-13, -8), new Vector2i(13, 8)).Owner;
            GiveGravity(em, grid);
            for (var x = -13; x <= 13; x++)
                for (var y = -8; y <= 8; y++)
                    if (x is -13 or 13 || y is -8 or 8 || x == 0 && y != 0)
                        SpawnAt(em, TestWall, grid, x, y);
            foreach (var p in new[] { (-5, 4), (-5, 5), (-5, -4), (-5, -5), (5, 4), (5, -4) })
                SpawnAt(em, TestWall, grid, p.Item1, p.Item2);
            door = SpawnPoweredDoorAt(em, "FirelockGlass", grid, 0, 0);
            em.System<SharedDoorSystem>().StartClosing(door);
            em.GetComponent<FirelockComponent>(door).Pressure = true;
            em.RemoveComponent<AirtightComponent>(door);
            if (mode == "open")
                em.DeleteEntity(door);
            if (mode is "stuck" or "pry")
            {
                var r = em.EnsureComponent<AccessReaderComponent>(door);
                em.System<AccessReaderSystem>().TrySetAccesses((door, r), new List<ProtoId<AccessLevelPrototype>> { "Xenoborg" });
            }
        });
        await WaitForNavmeshSettled(Pair, grid);
        var ops = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < size; i++)
                SpawnAt(em, "KsRandomHumanoidSpawnerOperativeRedacted", grid, -7 - i / 2, i % 2);
        });
        await Pair.RunTicksSync(1);
        await Server.WaitPost(() =>
        {
            var q = em.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (q.MoveNext(out var uid, out _, out var x))
                if (x.GridUid == grid)
                    ops.Add(uid);
            if (mode == "stuck")
                foreach (var t in ops.SelectMany(o => Contained(em, o)).Where(u => em.HasComponent<PryingComponent>(u) || (em.GetComponent<MetaDataComponent>(u).EntityPrototype?.ID is { } id && (id.Contains("Breaching") || id.Contains("WireStart") || id.Contains("Grenade")))).ToList())
                    em.DeleteEntity(t);
        });
        log.WriteLine("prying: " + string.Join(" | ", ops.Select(o => string.Join(",", Contained(em, o).Where(u => em.HasComponent<PryingComponent>(u)).Select(u => em.ToPrettyString(u).ToString())))));
        var lastSp = "";
        await Pair.RunSeconds(4f); // squad forms
        await Server.WaitPost(() =>
        {
            if (turret)
                turretUid = SpawnAt(em, "WeaponTurretSyndicate", grid, 6, 0);
        });
        var last = new string[ops.Count];
        var firstTarget = new float[ops.Count];
        var firstFace = new float[ops.Count];
        var switches = new int[ops.Count];
        var plans = new int[ops.Count];
        var lastPlan = new object?[ops.Count];
        Array.Fill(firstTarget, -1f);
        Array.Fill(firstFace, -1f);
        float doorOpen = -1, turretHurt = -1, attackerHurt = -1;
        var limit = attackAt < 0 ? 40 : attackAt + 12;
        for (var tick = 0; tick < limit * 30; tick++)
        {
            await Pair.RunTicksSync(2 - 1);
            await Server.WaitPost(() =>
            {
                var t = tick / 30f;
                if (attackAt >= 0 && tick == attackAt * 30)
                {
                    attacker = SpawnAt(em, "MobHuman", grid, -11, 5);
                    var f = em.System<NpcFactionSystem>();
                    f.ClearFactions(attacker);
                    f.AddFaction(attacker, "Syndicate");
                }
                if (attacker != default && em.EntityExists(attacker) && tick % 15 == 0 && attackerHurt < 0)
                    em.System<DamageableSystem>().TryChangeDamage(ops[0], new DamageSpecifier { DamageDict = { ["Blunt"] = 1 } }, origin: attacker, ignoreResistances: true);
                if (doorOpen < 0 && mode != "open" && em.GetComponent<DoorComponent>(door).State != DoorState.Closed && tick > 5)
                    doorOpen = t;
                if (turretHurt < 0 && turret && (!em.EntityExists(turretUid) || em.System<DamageableSystem>().GetTotalDamage(turretUid) > 0))
                    turretHurt = t;
                if (attackerHurt < 0 && attacker != default && em.System<DamageableSystem>().GetAllDamage(attacker).DamageDict.Any(d => d.Key.ToString() is "Piercing" && d.Value > 0))
                    attackerHurt = t - attackAt;
                var sq = em.AllEntityQueryEnumerator<NpcSquadPlanComponent>();
                var now = attacker == default ? "" : $"ATTACKER {em.GetComponentOrNull<Content.Shared.Mobs.Components.MobStateComponent>(attacker)?.CurrentState} ";
                while (sq.MoveNext(out _, out var spc))
                    now += $"{spc.Plan.State}/{spc.Plan.Goal}/{string.Join('>', spc.Plan.Steps.Take(spc.Plan.StepCount))}@{spc.Plan.CurrentStep} '{spc.Plan.Reason}' banned {spc.Plan.BannedActions} T={spc.Plan.TargetUid == turretUid};";
                if (now != lastSp)
                    log.WriteLine($"{t:0.00} SQUADPLAN {lastSp = now}");
                for (var i = 0; i < ops.Count; i++)
                {
                    var o = ops[i];
                    if (!em.EntityExists(o))
                        continue;
                    var htn = em.GetComponent<HTNComponent>(o);
                    if (htn.Plan != lastPlan[i])
                    {
                        plans[i]++;
                        lastPlan[i] = htn.Plan;
                    }
                    em.TryGetComponent<NPCRangedCombatComponent>(o, out var cb);
                    var target = cb == null ? "-" : cb.Target == turretUid ? "T" : cb.Target == attacker ? "A" : "?";
                    if (target == "A" && firstTarget[i] < 0)
                        firstTarget[i] = t - attackAt;
                    if (attacker != default && firstFace[i] < 0)
                    {
                        var d = (xf.GetWorldPosition(attacker) - xf.GetWorldPosition(o)).ToWorldAngle();
                        if (Math.Abs(Angle.ShortestDistance(xf.GetWorldRotation(o), d).Degrees) < 15)
                            firstFace[i] = t - attackAt;
                    }
                    var order = em.GetComponentOrNull<NpcOrderComponent>(o)?.Order;
                    string C(EntityUid u) => u != default && perc.TryGetContact(o, u, out var c) ? c.State.ToString() : "";
                    var op = htn.Plan == null ? "none" : string.Join(",", htn.Plan.BranchTraversalRecord) + ":" + htn.Plan.CurrentOperator.GetType().Name;
                    var plan = em.TryGetComponent<NpcSquadPlanComponent>(o, out var sp) ? $"{sp.Plan.State}/{string.Join('>', sp.Plan.Steps.Take(sp.Plan.StepCount))}@{sp.Plan.CurrentStep}" : "";
                    var s = $"tgt {target}/{cb?.Status} T:{C(turretUid)} A:{C(attacker)} {op} ord {order?.Kind}{(order?.OverCombat == true ? "!" : "")} br {em.HasComponent<NpcBreachingComponent>(o)} steer {em.GetComponentOrNull<NPCSteeringComponent>(o)?.Status} {plan}";
                    if (s != last[i])
                    {
                        if (last[i] != null && target != last[i].Substring(4, 1))
                            switches[i]++;
                        last[i] = s;
                        log.WriteLine($"{t:0.00} m{i} {em.GetComponent<TransformComponent>(o).LocalPosition.X:0.0},{em.GetComponent<TransformComponent>(o).LocalPosition.Y:0.0} {s}");
                    }
                }
            });
        }
        var name = $"turret={turret} mode={mode} at={attackAt} size={size} rep={rep}";
        string F(float[] a) => string.Join(" ", a.Select(v => v.ToString("0.00")));
        var sum = $"{name}: door {doorOpen:0.00} turretHurt {turretHurt:0.00} | attackerHurt {attackerHurt:0.00} target [{F(firstTarget)}] face [{F(firstFace)}] switches [{string.Join(" ", switches)}] plans [{string.Join(" ", plans)}]";
        var dir = Environment.GetEnvironmentVariable("KSPROBE")!;
        File.WriteAllText(Path.Combine(dir, name.Replace(' ', '_') + ".log"), sum + "\n" + log);
        File.AppendAllText(Path.Combine(dir, "summary.txt"), sum + "\n");
    }
}
