#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.NPC;
using Content.Shared.Doors.Components;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Live, real Redacted through the real HTN, mid-firefight: one is told to force a door with its jaws of life while a
///         hostile is in sight through a window, or was a moment ago and has ducked out of sight. The fight below orders in
///         the root used to replace the breach each time it planned: the jaws went away and the rifle came out, the order
///         started the breach again, and the hand flipped back and forth. Combat now waits for a pry under way unless the
///         breacher is being hurt or the hostile is close (<c>NpcDoorUser.breachInterruptRange</c>), and a
///         breach cut short waits a while before starting again.
/// </summary>
public sealed class KsNpcBreachUnderFireTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string RedactedSpawner = "KsRandomHumanoidSpawnerOperativeRedacted";

    private static readonly EntProtoId JawsOfLife = "JawsOfLife";
    private static readonly ProtoId<Content.Shared.Access.AccessLevelPrototype> NuclearOperativeAccess = "NuclearOperative";

    public enum FightScene
    {
        /// <summary>The breacher sees the hostile through a window by the door.</summary>
        SeenByBreacher,

        /// <summary>The stager sees it through a window further along; the breacher does not, and is called out to.</summary>
        SeenBySquadmate,

        /// <summary>Behind the wall, lost a moment ago by both.</summary>
        Lost,

        /// <summary>Seen by the breacher, within <c>NpcDoorUser.breachInterruptRange</c>: the fight may cut the breach short,
        ///     but it does not start over each time.</summary>
        Close,
    }

    [TestCase(FightScene.SeenByBreacher)]
    [TestCase(FightScene.SeenBySquadmate)]
    [TestCase(FightScene.Lost)]
    [TestCase(FightScene.Close)]
    public async Task TestBreachHoldsThroughAFirefight(FightScene scene)
    {
        if (!Server.ProtoMan.HasIndex<EntityPrototype>(RedactedSpawner))
            Assert.Ignore("the Redacted are in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var doorSystem = entManager.System<NpcDoorSystem>();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var tacticsSystem = entManager.System<NpcSquadTacticsSystem>();
        var orderSystem = entManager.System<NpcSquadOrderSystem>();
        var gameTiming = Server.ResolveDependency<IGameTiming>();
        var map = await Pair.CreateTestMap();
        var mobs = new List<EntityUid>();
        EntityUid gridUid = default, hostileUid = default, doorUid = default;

        // The hostile, beyond the wall, seen from the door through the window beside it: far enough not to cut the breach short, or right by it.
        //      SeenByBreacher sits at y 5 so the line from either spawn tile crosses the middle of the y 1-4 window, not its edge.
        //      Close starts out of sight and steps up to the window once the breach is under way (closeTile): a breacher who
        //      already sees a hostile that near doesn't start one, and then there is nothing to cut short.
        var closeTile = new Vector2i(1, 2);
        var hostileTile = scene switch
        {
            FightScene.Close => new Vector2i(8, -6),
            FightScene.SeenBySquadmate => new Vector2i(4, -6),
            FightScene.SeenByBreacher => new Vector2i(2, 5),
            _ => new Vector2i(2, 6),
        };
        var hostileClose = scene == FightScene.Close;
        var breacherSees = scene is FightScene.SeenByBreacher or FightScene.Close;
        var stagerSpot = scene == FightScene.SeenBySquadmate ? new Vector2(-1.5f, -5.5f) : new Vector2(-1.5f, -1.5f);

        await Server.WaitPost(() =>
        {
            tacticsSystem.UpdatesPaused = false;
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-13, -8), new Vector2i(13, 8)).Owner;
            GiveGravity(entManager, gridUid);

            for (var x = -13; x <= 13; x++)
            {
                for (var y = -8; y <= 8; y++)
                {
                    if (x is -13 or 13 || y is -8 or 8)
                        SpawnAt(entManager, TestWall, gridUid, x, y);
                    else if (x == 0 && y != 0)
                    {
                        var window = breacherSees && y is >= 1 and <= 4 ||
                                     scene == FightScene.SeenBySquadmate && y is -5 or -6;
                        SpawnAt(entManager, window ? TestWindow : TestWall, gridUid, x, y);
                    }
                }
            }

            // Shut to them: their ID cards carry Security, but not this.
            doorUid = SpawnPoweredDoorAt(entManager, TestSecurityAirlock, gridUid, 0, 0);
            var reader = entManager.GetComponent<Content.Shared.Access.Components.AccessReaderComponent>(doorUid);
            entManager.System<Content.Shared.Access.Systems.AccessReaderSystem>().TrySetAccesses((doorUid, reader), new List<ProtoId<Content.Shared.Access.AccessLevelPrototype>> { NuclearOperativeAccess });

            for (var i = 0; i < 2; i++)
            {
                SpawnAt(entManager, RedactedSpawner, gridUid, -3, i * 2 - 1);
            }

            hostileUid = SpawnAt(entManager, SyndicateMob, gridUid, hostileTile.X, hostileTile.Y);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid);
        });

        await Pair.RunTicksSync(200);

        await Server.WaitPost(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (uid != hostileUid && transformComponent.MapID == map.MapId)
                {
                    mobs.Add(uid);
                    entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(uid);
                }
            }
        });

        Assert.That(mobs, Has.Count.EqualTo(2));

        var breacherUid = mobs[0];
        var stagerUid = mobs[1];
        EntityUid toolUid = default;
        await Server.WaitPost(() =>
        {
            // Put them where the scene needs them: the 200 settle ticks let them wander, so a random seed could leave the
            //      breacher out of sight of the hostile and make the test prove nothing.
            var transformSystem = entManager.System<SharedTransformSystem>();
            transformSystem.SetCoordinates(breacherUid, new EntityCoordinates(gridUid, new Vector2(-1.5f, 2.5f)));
            transformSystem.SetCoordinates(stagerUid, new EntityCoordinates(gridUid, stagerSpot));

            // The Redacted carry charges, not jaws: a lead with a tool, as the NT paramilitary carry, in its chest rig.
            Assert.That(entManager.System<Content.Shared.Inventory.InventorySystem>().TryGetSlotEntity(breacherUid, "belt", out var beltUid),
                "the test needs the breacher wearing a belt");
            var jawsUid = entManager.SpawnEntity(JawsOfLife, entManager.GetComponent<TransformComponent>(breacherUid).Coordinates);
            Assert.That(entManager.System<Content.Shared.Storage.EntitySystems.SharedStorageSystem>().Insert(beltUid!.Value, jawsUid, out _, playSound: false),
                "the test needs the jaws in the breacher's belt");
            // Not asked of the door: one being bumped is Denying, not Closed, and pries nothing that moment.
            toolUid = jawsUid;
        });

        var tickRate = (int) gameTiming.TickRate;
        var changes = 0;
        string? lastHand = null;
        var breaches = 0;
        var interruptions = 0;
        var wasBreaching = false;
        var sawHostile = false;
        var stagerSawHostile = false;
        string? lastRecord = null;
        DoorState? lastDoorState = null;
        var log = new StringBuilder();

        void StageLostContact(EntityUid memberUid)
        {
            // Lost a moment ago, beyond the wall: the fight is still on.
            var now = gameTiming.CurTime;
            var seen = now - TimeSpan.FromSeconds(1);
            var believed = entManager.GetComponent<TransformComponent>(hostileUid).Coordinates;
            perceptionSystem.SetContact(memberUid, hostileUid, new NpcContact(NpcContactState.Lost,
                seen, seen, seen, believed, default, null, Reacted: true, ReactAt: seen,
                Traits: NpcContactTraits.Seen | NpcContactTraits.Armed));
        }

        for (var tick = 0; tick < 8 * tickRate; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                if (tick % 30 == 0)
                {
                    // The squad's orders, as its tactics would give them, given again as they would be.
                    tacticsSystem.UpdatesPaused = true;
                    orderSystem.IssueOrder(breacherUid, NpcOrderKind.Breach, new EntityCoordinates(gridUid, new Vector2(-0.5f, 0.5f)),
                        targetUid: doorUid, toolUid: toolUid);
                    orderSystem.IssueOrder(stagerUid, NpcOrderKind.Stage, new EntityCoordinates(gridUid, stagerSpot),
                        targetUid: doorUid);

                    if (scene == FightScene.Lost)
                    {
                        StageLostContact(breacherUid);
                        StageLostContact(stagerUid);
                    }
                }

                if (perceptionSystem.IsVisible(breacherUid, hostileUid))
                    sawHostile = true;

                if (perceptionSystem.IsVisible(stagerUid, hostileUid))
                    stagerSawHostile = true;

                var hand = handsSystem.GetActiveHand(breacherUid);
                if (lastHand != null && hand != lastHand)
                {
                    changes++;
                    log.Append($"[t{tick} hand {lastHand}->{hand}]");
                }

                lastHand = hand;

                var breaching = doorSystem.IsBreaching(breacherUid, doorUid);
                if (breaching && !wasBreaching)
                {
                    breaches++;
                    log.Append($"[t{tick} breach]");

                    if (hostileClose && breaches == 1)
                    {
                        entManager.System<SharedTransformSystem>().SetCoordinates(hostileUid,
                            new EntityCoordinates(gridUid, closeTile + new Vector2(0.5f, 0.5f)));
                    }
                }
                else if (!breaching && wasBreaching)
                {
                    log.Append($"[t{tick} breach ended]");
                    if (entManager.GetComponent<DoorComponent>(doorUid).State is not (DoorState.Open or DoorState.Opening))
                        interruptions++;
                }

                wasBreaching = breaching;

                var doorStateNow = entManager.GetComponent<DoorComponent>(doorUid).State;
                if (doorStateNow != lastDoorState)
                {
                    log.Append($"[t{tick} door {doorStateNow}]");
                    lastDoorState = doorStateNow;
                }

                var record = entManager.GetComponent<HTNComponent>(breacherUid).Plan is { } plan
                    ? string.Join(",", plan.BranchTraversalRecord)
                    : "none";
                if (record != lastRecord)
                {
                    log.Append($"[t{tick} plan {record}]");
                    lastRecord = record;
                }
            });
        }

        var doorState = entManager.GetComponent<DoorComponent>(doorUid).State;

        if (breacherSees)
            Assert.That(sawHostile, $"the test needs the breacher to see the hostile through the window: {log}");
        else
            Assert.That(sawHostile, Is.False, $"the test needs the hostile out of the breacher's sight: {log}");

        if (scene == FightScene.SeenBySquadmate)
            Assert.That(stagerSawHostile, $"the test needs the stager to see the hostile through its window: {log}");

        if (hostileClose)
        {
            Assert.That(breaches, Is.GreaterThanOrEqualTo(1), $"the test needs the breach to start before the hostile shows up, door {doorState}: {log}");

            // Cut short by the fight, as it may be, but never flipping back and forth: each restart waits.
            Assert.That(interruptions, Is.GreaterThanOrEqualTo(1), $"a hostile this close should cut the breach short, door {doorState}: {log}");
            Assert.That(breaches, Is.LessThanOrEqualTo(3), $"breach restarted {breaches} times, door {doorState}: {log}");
            Assert.That(changes, Is.LessThanOrEqualTo(6), $"the breacher swapped hands {changes} times, door {doorState}: {log}");
            return;
        }

        Assert.Multiple(() =>
        {
            Assert.That(breaches, Is.EqualTo(1), $"the breach should start once and hold, started {breaches} times, door {doorState}: {log}");
            Assert.That(changes, Is.LessThanOrEqualTo(2), $"the breacher swapped hands {changes} times, door {doorState}: {log}");
            Assert.That(doorState is DoorState.Open or DoorState.Opening || doorSystem.IsBreaching(breacherUid, doorUid),
                $"the door should be open or still being forced, door {doorState}: {log}");
        });
    }
}
