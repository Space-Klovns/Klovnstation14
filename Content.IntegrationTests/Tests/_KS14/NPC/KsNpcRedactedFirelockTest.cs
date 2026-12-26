#nullable enable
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
///         look at. They do not swap their rifle and the jaws of life every tick at the firelock.
/// </summary>
public sealed class KsNpcRedactedFirelockTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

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

            // Their access must not override a locked firelock: it has to be forced.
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

        var tickRate = (int) Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        var changes = new int[mobs.Count];
        var lastHands = new string?[mobs.Count];
        var breaches = new int[mobs.Count];
        var wasBreaching = new bool[mobs.Count];
        var log = new StringBuilder();

        // Noise from beyond the door, for as long as we watch.
        for (var tick = 0; tick < 6 * tickRate; tick++)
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
                    if (lastHands[i] != null && hand != lastHands[i])
                    {
                        changes[i]++;
                        log.Append($"[m{i} t{tick} {lastHands[i]}->{hand}]");
                    }

                    lastHands[i] = hand;
                    var breaching = entManager.HasComponent<NpcBreachingComponent>(mobs[i]);
                    if (breaching && !wasBreaching[i])
                    {
                        breaches[i]++;
                        log.Append($"[m{i} t{tick} breach]");
                    }

                    wasBreaching[i] = breaching;
                }
            });
        }

        var state = entManager.GetComponent<DoorComponent>(firelockUid).State;
        var x0 = transformSystem.GetWorldPosition(mobs[0]).X;
        var x1 = transformSystem.GetWorldPosition(mobs[1]).X;
        Assert.Multiple(() =>
        {
            Assert.That(changes[0], Is.LessThanOrEqualTo(4), $"mob 0 swapped hands: {log} fire {state} x {x0} {x1}");
            Assert.That(changes[1], Is.LessThanOrEqualTo(4), $"mob 1 swapped hands: {log} fire {state} x {x0} {x1}");
        });
    }
}
