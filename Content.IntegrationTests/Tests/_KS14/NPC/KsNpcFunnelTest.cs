#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Funnel;
using Content.Server._KS14.NPC.Squad;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The fatal funnel (<see cref="NpcFunnelSystem"/>): what counts as a funnel, and, live through real operatives, one in a
///         corridor with a hostile down it leaves, where one with nobody there does not.
/// </summary>
public sealed class KsNpcFunnelTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";

    /// <summary>
    ///     Corridors 11 long along x 0 to 10, one, two and four wide, and a room 6 by 6.
    /// </summary>
    [Test]
    public async Task TestOnlyANarrowCorridorIsAFunnel()
    {
        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var funnelSystem = entManager.System<NpcFunnelSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, walkerUid = default;
        var min = new Vector2i(-3, -3);
        var max = new Vector2i(24, 12);

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;
            GiveGravity(entManager, gridUid);

            foreach (var y in new[] { -1, 1, 4, 9 })
            {
                for (var x = -1; x <= 11; x++)
                    SpawnAt(entManager, "WallSolid", gridUid, x, y);
            }

            for (var y = 0; y <= 8; y++)
            {
                SpawnAt(entManager, "WallSolid", gridUid, -1, y);
                SpawnAt(entManager, "WallSolid", gridUid, 11, y);
            }

            for (var x = 12; x <= 20; x++)
            {
                SpawnAt(entManager, "WallSolid", gridUid, x, -1);
                SpawnAt(entManager, "WallSolid", gridUid, x, 6);
            }

            for (var y = 0; y <= 5; y++)
            {
                SpawnAt(entManager, "WallSolid", gridUid, 12, y);
                SpawnAt(entManager, "WallSolid", gridUid, 20, y);
            }

            walkerUid = SpawnAt(entManager, SyndicateMob, gridUid, 1, 0);
        });

        await WaitForNavmesh(Pair, gridUid, min, max);
        await WaitForNavmeshSettled(Pair, gridUid);

        EntityCoordinates At(int x, int y) => new(gridUid, new Vector2(x + 0.5f, y + 0.5f));

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(funnelSystem.IsLaneNarrow(walkerUid, At(1, 0), At(9, 0), 2, 10f), "one wide");
                Assert.That(funnelSystem.IsLaneNarrow(walkerUid, At(1, 2), At(9, 2), 2, 10f), "two wide");
                Assert.That(funnelSystem.IsLaneNarrow(walkerUid, At(1, 6), At(9, 6), 2, 10f), Is.False, "four wide");
                Assert.That(funnelSystem.IsLaneNarrow(walkerUid, At(13, 2), At(19, 2), 2, 10f), Is.False, "a room");
                Assert.That(funnelSystem.IsLaneNarrow(walkerUid, At(1, 0), At(9, 2), 2, 10f), Is.False, "through a wall");
            });
        });
    }

    /// <summary>
    ///     Two rows, ten tiles apart, each a corridor along x 0 to 14 and opening into a room: a hostile at the mouth of each,
    ///         an operative 12 in; the first knows funnels, the second (the control) does not. Over the run the first leaves the
    ///         corridor, the second stays.
    /// </summary>
    [Test]
    public async Task TestOperativeLeavesAFunnelWithAHostileDownIt()
    {
        if (!Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var htnSystem = entManager.System<HTNSystem>();
        var steeringSystem = entManager.System<NPCSteeringSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        var min = new Vector2i(-4, -18);
        var max = new Vector2i(26, 10);

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;
            GiveGravity(entManager, gridUid);

            foreach (var rowY in new[] { 0, -10 })
            {
                for (var x = -1; x <= 14; x++)
                {
                    SpawnAt(entManager, "WallSolid", gridUid, x, rowY + 1);
                    SpawnAt(entManager, "WallSolid", gridUid, x, rowY - 1);
                }

                SpawnAt(entManager, "WallSolid", gridUid, -1, rowY);

                // The room it opens into.
                for (var y = -5; y <= 5; y++)
                {
                    SpawnAt(entManager, "WallSolid", gridUid, 24, rowY + y);
                    if (y is < -1 or > 1)
                    {
                        SpawnAt(entManager, "WallSolid", gridUid, 15, rowY + y);
                    }
                }

                for (var x = 15; x <= 24; x++)
                {
                    SpawnAt(entManager, "WallSolid", gridUid, x, rowY + 5);
                    SpawnAt(entManager, "WallSolid", gridUid, x, rowY - 5);
                }
            }

            foreach (var rowY in new[] { 0, -10 })
            {
                var hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 0, rowY);
                entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid);
            }

            SpawnAt(entManager, "KsRandomHumanoidSpawnerOperativeSynArmedPistol", gridUid, 12, 0);
            SpawnAt(entManager, "KsRandomHumanoidSpawnerOperativeSynArmedPistol", gridUid, 12, -10);
        });

        await WaitForNavmesh(Pair, gridUid, min, max);
        await WaitForNavmeshSettled(Pair, gridUid);
        await Pair.RunTicksSync(60);

        var operatives = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapID != map.MapId || !entManager.HasComponent<NpcFunnelComponent>(uid))
                    continue;

                // The control on the second row does not know funnels.
                if (transformSystem.GetWorldPosition(uid).Y < -5f)
                    entManager.RemoveComponent<NpcFunnelComponent>(uid);

                entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(uid);
                operatives.Add(uid);
            }
        });

        Assert.That(operatives, Has.Count.EqualTo(2), "both operatives should have spawned, with funnel awareness (the base operatives own)");

        // Each in its corridor, 12 in.
        EntityUid fightingUid = default, controlUid = default;
        await Server.WaitPost(() =>
        {
            foreach (var uid in operatives)
            {
                var onFirstRow = transformSystem.GetWorldPosition(uid).Y > -5f;
                if (onFirstRow)
                    fightingUid = uid;
                else
                    controlUid = uid;

                // They have been fighting since they spawned: drop what they were doing, or one already walking to the room
                // carries on from where it is put, and leaves the corridor before it has thought about anything.
                var htnEntity = new Entity<HTNComponent>(uid, entManager.GetComponent<HTNComponent>(uid));
                htnSystem.SetHTNEnabled(htnEntity, false);
                steeringSystem.Unregister(uid);
                transformSystem.SetCoordinates(uid, new EntityCoordinates(gridUid, new Vector2(12.5f, onFirstRow ? 0.5f : -9.5f)));
                htnSystem.SetHTNEnabled(htnEntity, true);
            }
        });

        var samples = 0;
        var fightingInside = 0;
        var controlInside = 0;
        int? fightingLeftAt = null, controlLeftAt = null;

        for (var tick = 0; tick < 600; tick += 10)
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() =>
            {
                samples++;
                if (transformSystem.GetWorldPosition(fightingUid).X < 14.9f)
                    fightingInside++;
                else
                    fightingLeftAt ??= tick;

                if (transformSystem.GetWorldPosition(controlUid).X < 14.9f)
                    controlInside++;
                else
                    controlLeftAt ??= tick;
            });
        }

        TestContext.Out.WriteLine($"in the corridor: aware {fightingInside}/{samples} left at {fightingLeftAt}, control {controlInside}/{samples} left at {controlLeftAt}");

        Assert.Multiple(() =>
        {
            Assert.That(fightingLeftAt, Is.Not.Null.And.LessThanOrEqualTo(300), "with a hostile down the corridor, it should be out of it within five seconds");
            // Not strictly before: the control may step out for cover too, and both can be first seen out on the same sample.
            Assert.That(controlLeftAt is null || controlLeftAt >= fightingLeftAt, "and no later than the one that does not know funnels");
            Assert.That(controlInside, Is.GreaterThan(fightingInside), "spending less of the run in it");
        });
    }
}
