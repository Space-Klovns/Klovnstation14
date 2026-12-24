#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The longest an NPC may take to act on a change that nothing tells it about: a hostile stepping into sight, a target
///         stepping behind a wall. Each is only looked for every so often, so each is tried at many different moments and
///         the slowest counts.
/// </summary>
public sealed class KsNpcResponseDelayTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const int Mobs = 16;

    /// <summary>
    ///     Allowed on top of each delay: a timer that runs out between two ticks waits for the second.
    /// </summary>
    private const int SlackTicks = 1;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobLoner
  id: KsResponseDelayTestShooter
  components:
  - type: Hands
  - type: ComplexInteraction
  - type: CombatMode
";

    /// <summary>
    ///     The time a hostile may be in plain sight unseen, and a target behind a wall still count as in sight.
    /// </summary>
    private static readonly TimeSpan MaxSightDelay = TimeSpan.FromSeconds(0.1);

    [Test]
    public async Task TestHostileInTheOpenIsSeen()
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        var (gridUid, targetUid) = await SetUpGrid();
        var observers = new List<EntityUid>();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();

        for (var i = 0; i < Mobs; i++)
        {
            await server.WaitPost(() =>
            {
                var uid = SpawnAt(entManager, LonerMob, gridUid, 0, i % 5);
                entManager.System<NPCSystem>().WakeNPC(uid);
                observers.Add(uid);
            });
            await Pair.RunTicksSync(1);
        }

        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            foreach (var observer in observers)
            {
                Assert.That(perceptionSystem.TryGetContact(observer, targetUid, out _), Is.False, "it is behind the wall");
            }

            Move(targetUid, gridUid, OpenSpot);
        });

        await Pair.RunTicksSync(Ticks(MaxSightDelay));

        await server.WaitAssertion(() =>
        {
            for (var i = 0; i < observers.Count; i++)
            {
                Assert.That(perceptionSystem.TryGetContact(observers[i], targetUid, out _),
                    $"NPC {i} still had not seen the hostile after {MaxSightDelay.TotalSeconds}s");
            }
        });
    }

    [Test]
    public async Task TestTargetBehindWallIsLost()
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        var (gridUid, targetUid) = await SetUpGrid();
        var rangedComponents = new List<NPCRangedCombatComponent>();

        await server.WaitPost(() => Move(targetUid, gridUid, OpenSpot));

        // Started a tick apart, so between them they are at every point of the wait for their next look.
        for (var i = 0; i < Mobs; i++)
        {
            await server.WaitAssertion(() =>
            {
                var handsSystem = entManager.System<SharedHandsSystem>();
                var shooterUid = SpawnAt(entManager, "KsResponseDelayTestShooter", gridUid, 0, i % 5);
                handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
                Assert.That(handsSystem.TryPickup(shooterUid, SpawnAt(entManager, TestPistol, gridUid, 0, i % 5), "right"));

                var rangedComponent = entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid);
                rangedComponent.Target = targetUid;
                rangedComponent.ShootDelay = float.MaxValue; // only its sight is of interest, and it would run dry
                rangedComponents.Add(rangedComponent);
            });
            await Pair.RunTicksSync(1);
        }

        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            foreach (var rangedComponent in rangedComponents)
            {
                Assert.That(rangedComponent.TargetInLOS, "control: it sees the target in the open");
            }

            Move(targetUid, gridUid, HiddenSpot);
        });

        await Pair.RunTicksSync(Ticks(MaxSightDelay));

        await server.WaitAssertion(() =>
        {
            for (var i = 0; i < rangedComponents.Count; i++)
            {
                Assert.That(rangedComponents[i].TargetInLOS, Is.False,
                    $"NPC {i} still had its target in sight {MaxSightDelay.TotalSeconds}s after it went behind a wall");
            }
        });
    }

    private static readonly Vector2 OpenSpot = new(4.5f, 2.5f);
    private static readonly Vector2 HiddenSpot = new(9.5f, 2.5f);

    /// <summary>
    ///     A floor with a wall across all of it, and a hostile on the far side.
    /// </summary>
    private async Task<(EntityUid GridUid, EntityUid TargetUid)> SetUpGrid()
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, targetUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid,
                new Vector2i(-1, -8), new Vector2i(11, 12)).Owner;

            for (var y = -8; y <= 12; y++)
            {
                SpawnAt(entManager, TestWall, gridUid, 7, y);
            }

            targetUid = entManager.SpawnEntity(NanoTrasenMob, new EntityCoordinates(gridUid, HiddenSpot));
        });

        await Pair.RunTicksSync(5);
        return (gridUid, targetUid);
    }

    private void Move(EntityUid uid, EntityUid gridUid, Vector2 position)
    {
        Pair.Server.EntMan.System<SharedTransformSystem>().SetCoordinates(uid, new EntityCoordinates(gridUid, position));
    }

    private int Ticks(TimeSpan delay)
    {
        var timing = Pair.Server.ResolveDependency<IGameTiming>();
        return (int)Math.Ceiling(delay / timing.TickPeriod) + SlackTicks;
    }
}
