#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using System.Numerics;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Live, real Redacted through the real HTN: an airlock and a firelock on one tile between them and a noise they go to
///         look at. They get through it, unless the firelock is holding something back: that they leave shut. They do not swap
///         their rifle and the jaws of life at it either way.
/// </summary>
public sealed class KsNpcRedactedFirelockTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>
    ///     Far longer than they take to form a squad.
    /// </summary>
    private const int SettleTicks = 600;

    private const string RedactedSpawner = "KsRandomHumanoidSpawnerOperativeRedacted";

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task TestRedactedDoNotSwapAtAFirelock(bool locked, bool airlockFirst)
    {
        if (!Server.ProtoMan.HasIndex<EntityPrototype>(RedactedSpawner))
            Assert.Ignore("the Redacted are in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var map = await Pair.CreateTestMap();
        var mobs = new List<EntityUid>();
        EntityUid gridUid = default, hostileUid = default, firelockUid = default;

        await Server.WaitPost(() =>
        {
            entManager.System<NpcSquadTacticsSystem>().UpdatesPaused = false;
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-13, -8), new Vector2i(13, 8)).Owner;
            GiveGravity(entManager, gridUid);

            for (var x = -13; x <= 13; x++)
            {
                for (var y = -8; y <= 8; y++)
                {
                    if (x is -13 or 13 || y is -8 or 8 || x == 0 && y != 0)
                        SpawnAt(entManager, TestWall, gridUid, x, y);
                }
            }

            if (airlockFirst)
                SpawnPoweredDoorAt(entManager, TestAirlock, gridUid, 0, 0);

            firelockUid = SpawnPoweredDoorAt(entManager, "Firelock", gridUid, 0, 0);

            if (!airlockFirst)
                SpawnPoweredDoorAt(entManager, TestAirlock, gridUid, 0, 0);

            entManager.System<SharedDoorSystem>().StartClosing(firelockUid);
            entManager.GetComponent<FirelockComponent>(firelockUid).Pressure = locked;
            entManager.RemoveComponent<Content.Server.Atmos.Components.AirtightComponent>(firelockUid);

            // Their access must not override a locked firelock.
            if (locked)
            {
                var reader = entManager.GetComponent<Content.Shared.Access.Components.AccessReaderComponent>(firelockUid);
                entManager.System<Content.Shared.Access.Systems.AccessReaderSystem>().TrySetAccesses((firelockUid, reader), new List<Robust.Shared.Prototypes.ProtoId<Content.Shared.Access.AccessLevelPrototype>> { "NuclearOperative" });
            }

            for (var i = 0; i < 2; i++)
            {
                SpawnAt(entManager, RedactedSpawner, gridUid, -8, i - 1);
            }

            hostileUid = SpawnAt(entManager, SyndicateMob, gridUid, 10, 5);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid);
        });

        // Until they are in a squad, and the firelock has closed.
        var shut = false;
        for (var waited = 0; waited < SettleTicks && (mobs.Count < 2 || !shut); waited += 10)
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() =>
            {
                mobs.Clear();
                var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
                while (enumerator.MoveNext(out var uid, out var squadMemberComponent, out var transformComponent))
                {
                    if (uid != hostileUid && transformComponent.MapID == map.MapId && squadMemberComponent.Squad != null)
                        mobs.Add(uid);
                }

                shut = entManager.GetComponent<DoorComponent>(firelockUid).State == DoorState.Closed;
            });
        }

        Assert.That(mobs, Has.Count.EqualTo(2), "the test needs the two of them in a squad");
        Assert.That(shut, "the test needs the firelock shut");

        await Server.WaitPost(() =>
        {
            foreach (var mobUid in mobs)
            {
                entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(mobUid);
            }
        });

        var tickRate = (int) Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var watchTicks = 6 * tickRate;
        var changes = new int[mobs.Count];
        var lastHands = new string?[mobs.Count];
        var breaches = new int[mobs.Count];
        var lastBreaches = new NpcBreachingComponent?[mobs.Count];
        var crossed = new bool[mobs.Count];
        var furthest = float.MinValue;
        var log = new StringBuilder();

        // Watching their hands for six seconds, and each for as long as it takes to get through.
        for (var tick = 0; tick < watchTicks || tick < 20 * tickRate && !System.Array.TrueForAll(crossed, through => through); tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                if (tick % 60 == 0)
                {
                    // A reason to cross: look into the room beyond the door.
                    var tacticsSystem = entManager.System<NpcSquadTacticsSystem>();
                    var orderSystem = entManager.System<NpcSquadOrderSystem>();
                    tacticsSystem.UpdatesPaused = true;
                    foreach (var mob in mobs)
                    {
                        orderSystem.IssueOrder(mob, NpcOrderKind.Investigate, new EntityCoordinates(gridUid, new Vector2(8.5f, 0.5f)));
                    }
                }

                for (var i = 0; i < mobs.Count; i++)
                {
                    var hand = handsSystem.GetActiveHand(mobs[i]);
                    if ((tick < watchTicks || !crossed[i]) && lastHands[i] != null && hand != lastHands[i])
                    {
                        changes[i]++;
                        log.Append($"[m{i} t{tick} {lastHands[i]}->{hand}]");
                    }

                    lastHands[i] = hand;
                    // The component itself: one given up and begun again within a tick is another breach.
                    entManager.TryGetComponent<NpcBreachingComponent>(mobs[i], out var breachingComponent);
                    if (breachingComponent != null && breachingComponent != lastBreaches[i])
                    {
                        breaches[i]++;
                        log.Append($"[m{i} t{tick} breach]");
                    }

                    lastBreaches[i] = breachingComponent;
                    furthest = MathF.Max(furthest, transformSystem.GetWorldPosition(mobs[i]).X);
                    crossed[i] |= transformSystem.GetWorldPosition(mobs[i]).X > 1f;
                }
            });
        }

        var state = $"{log} firelock {entManager.GetComponent<DoorComponent>(firelockUid).State} x {transformSystem.GetWorldPosition(mobs[0]).X} {transformSystem.GetWorldPosition(mobs[1]).X}";
        Assert.Multiple(() =>
        {
            Assert.That(crossed, Is.All.EqualTo(!locked), $"both should get through an unlocked firelock, and neither through a locked one: {state}");
            // One that never got to the firelock leaves it shut too.
            Assert.That(furthest, Is.GreaterThan(-2f), $"one of them should walk up to the firelock: {state}");
            Assert.That(breaches, Is.All.Zero, $"an unlocked firelock needs no forcing, and a locked one is left shut: {state}");
            Assert.That(changes[0], Is.LessThanOrEqualTo(4), $"mob 0 swapped hands: {state}");
            Assert.That(changes[1], Is.LessThanOrEqualTo(4), $"mob 1 swapped hands: {state}");
        });
    }
}
