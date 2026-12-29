#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Live, a real Redacted through the real HTN, forcing a door in its way with its jaws of life while something keeps
///         ending its plans or cutting the pry short. Each time used to throw the pry away and start it over with the next
///         plan, about twice a second: rifle, jaws, rifle, and never through the door.
/// </summary>
public sealed class KsNpcBreachHeldTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string RedactedSpawner = "KsRandomHumanoidSpawnerOperativeRedacted";

    private static readonly ProtoId<AccessLevelPrototype> NuclearOperativeAccess = "NuclearOperative";
    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";

    public enum Trouble
    {
        /// <summary>The order it is walking on is taken back and given again, over and over.</summary>
        OrderTakenBack,

        /// <summary>It keeps being hurt, by nobody: bleeding, say.</summary>
        Bleeding,

        /// <summary>Someone keeps hurting it, too little to stop the pry by itself. The fight comes first, but it does not
        ///     take turns with the pry.</summary>
        Grazed,

        /// <summary>Someone keeps hurting it, enough to stop the pry by itself.</summary>
        Shot,
    }

    /// <summary>
    ///     A Redacted in one room, a room it has to force its way into, and someone walled in to be the one hurting it.
    /// </summary>
    private async Task<(EntityUid GridUid, EntityUid AttackerUid, EntityUid NpcUid)> SetUpScene()
    {
        if (!Server.ProtoMan.HasIndex<EntityPrototype>(RedactedSpawner))
            Assert.Ignore("the Redacted are in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, doorUid = default, attackerUid = default, npcUid = default;

        await Server.WaitPost(() =>
        {
            entManager.System<NpcSquadTacticsSystem>().UpdatesPaused = true;
            gridUid = MakeGrid(entManager, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, new Vector2i(-7, -4), new Vector2i(7, 4)).Owner;
            GiveGravity(entManager, gridUid);

            // Two rooms with a door between, and the attacker walled in, in a corner: only who it is matters.
            for (var x = -7; x <= 7; x++)
            {
                for (var y = -4; y <= 4; y++)
                {
                    if (x is -7 or 7 || y is -4 or 4 || x == 0 && y != 0 || (x, y) is (-5, 3) or (-6, 2))
                        SpawnAt(entManager, TestWall, gridUid, x, y);
                }
            }

            // Not what its access opens, so it has to be forced.
            doorUid = SpawnPoweredDoorAt(entManager, TestSecurityAirlock, gridUid, 0, 0);
            entManager.System<AccessReaderSystem>().TrySetAccesses((doorUid, entManager.GetComponent<AccessReaderComponent>(doorUid)),
                new List<ProtoId<AccessLevelPrototype>> { NuclearOperativeAccess });

            attackerUid = SpawnAt(entManager, SyndicateMob, gridUid, -6, 3);
            SpawnAt(entManager, RedactedSpawner, gridUid, -2, 0);
        });

        await WaitForNavmeshSettled(Pair, gridUid);

        await Server.WaitAssertion(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (uid != attackerUid && transformComponent.MapID == map.MapId)
                    npcUid = uid;
            }

            Assert.That(npcUid, Is.Not.EqualTo(default(EntityUid)), "the test needs its Redacted");
        });

        return (gridUid, attackerUid, npcUid);
    }

    [TestCase(Trouble.OrderTakenBack)]
    [TestCase(Trouble.Bleeding)]
    [TestCase(Trouble.Grazed)]
    [TestCase(Trouble.Shot)]
    public async Task TestGetsThroughADoorItForces(Trouble trouble)
    {
        var (gridUid, attackerUid, npcUid) = await SetUpScene();
        var entManager = Server.EntMan;
        var handsSystem = entManager.System<SharedHandsSystem>();
        var orderSystem = entManager.System<NpcSquadOrderSystem>();
        var tickRate = (int) Server.Timing.TickRate;

        // Half a second between, shorter than a pry takes. Someone hurting it stops after a while: then it has to get through.
        var troubleInterval = tickRate / 2;
        var restartDelay = NpcDoorUserComponent.DefaultBreachRestartDelay;
        var fights = trouble is Trouble.Grazed or Trouble.Shot;
        var fightTime = restartDelay * 1.5;
        var firstBreachTick = -1;
        var breaches = 0;
        var swaps = 0;
        var wasBreaching = false;
        var crossed = false;
        string? lastHand = null;
        var log = new StringBuilder();

        for (var tick = 0; tick < 30 * tickRate && !crossed; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                if (tick % troubleInterval == 0)
                {
                    if (trouble == Trouble.OrderTakenBack && entManager.TryGetComponent<NpcOrderComponent>(npcUid, out var orderComponent))
                        orderSystem.ClearOrder((npcUid, orderComponent));

                    orderSystem.IssueOrder(npcUid, NpcOrderKind.Investigate, new EntityCoordinates(gridUid, new Vector2(4.5f, 0.5f)));

                    if (trouble != Trouble.OrderTakenBack && firstBreachTick >= 0 &&
                        (!fights || tick - firstBreachTick < fightTime.TotalSeconds * tickRate))
                    {
                        // Healed first: it is not to go and see to its wounds instead.
                        var damageableSystem = entManager.System<DamageableSystem>();
                        damageableSystem.ClearAllDamage(npcUid);
                        damageableSystem.TryChangeDamage(npcUid, new DamageSpecifier(Server.ProtoMan.Index(BluntDamage), trouble == Trouble.Shot ? 3 : 0.5f),
                            ignoreResistances: true, origin: fights ? attackerUid : null);
                    }
                }

                var breaching = entManager.HasComponent<NpcBreachingComponent>(npcUid);
                if (breaching && !wasBreaching)
                {
                    breaches++;
                    log.Append($"[t{tick} breach]");
                    if (firstBreachTick < 0)
                        firstBreachTick = tick;
                }

                wasBreaching = breaching;

                var hand = handsSystem.GetActiveHand(npcUid);
                if (lastHand != null && hand != lastHand)
                {
                    swaps++;
                    log.Append($"[t{tick} hand {lastHand}->{hand}]");
                }

                lastHand = hand;
                crossed = entManager.GetComponent<TransformComponent>(npcUid).LocalPosition.X > 1f;
            });
        }

        // There and back for each breach: one, and one more for every delay the fight went on for.
        var maxBreaches = fights ? 1 + (int) Math.Ceiling(fightTime / restartDelay) : 1;
        Assert.Multiple(() =>
        {
            Assert.That(breaches, Is.GreaterThanOrEqualTo(1), $"the test needs it to force the door: {log}");
            Assert.That(swaps, Is.LessThanOrEqualTo(2 * maxBreaches), $"it swapped its rifle and the jaws {swaps} times: {log}");
            Assert.That(!fights || breaches > 1, $"someone hurting it should have it leave the pry to fight: {log}");
            Assert.That(crossed, $"it should get through the door: {log}");
        });
    }

    /// <summary>
    ///     A plan's order to take cover, from a charge about to go off say, does not wait for the pry: the squad has seconds.
    /// </summary>
    [Test]
    public async Task TestTakingCoverDoesNotWaitForThePry()
    {
        var (gridUid, attackerUid, npcUid) = await SetUpScene();
        var entManager = Server.EntMan;
        var orderSystem = entManager.System<NpcSquadOrderSystem>();
        var tickRate = (int) Server.Timing.TickRate;

        await Server.WaitPost(() => orderSystem.IssueOrder(npcUid, NpcOrderKind.Stage, new EntityCoordinates(gridUid, new Vector2(4.5f, 0.5f)), overCombat: true));

        var breaching = false;
        for (var tick = 0; tick < 20 * tickRate && !breaching; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => breaching = entManager.HasComponent<NpcBreachingComponent>(npcUid));
        }

        Assert.That(breaching, "the test needs it to force the door on its way");

        await Server.WaitPost(() => orderSystem.IssueOrder(npcUid, NpcOrderKind.TakeCover, entManager.GetComponent<TransformComponent>(attackerUid).Coordinates, overCombat: true));

        // Long enough to plan, and far less than the pry takes.
        await Pair.RunSeconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(entManager.HasComponent<NpcBreachingComponent>(npcUid), Is.False, "it should leave the pry to take cover");
        });
    }
}
