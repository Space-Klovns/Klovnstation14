#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.Atmos.Components;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.NPC;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Prying.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Live operatives that see a hostile through glass their guns cannot shoot through, with an open doorway further along the
///         wall. The way there takes them out of its sight, and they keep going rather than stop to watch for it to come back.
///         Before, each time the walk lost sight of it they stood for the whole of a hunt's watch, a few seconds, and by turns
///         walked back into sight and out of it.
/// </summary>
[TestFixture]
public sealed class KsNpcShotlessApproachTest : GameTest
{
    // Connected: a real NPC only runs while a player is about.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string Operative = "KsRandomHumanoidSpawnerOperativeSynArmedPistol";
    private const string Turret = "KsWeaponTurretNanoTrasenHeavy";

    /// <summary>
    ///     How long they get, at most, in ticks: 60s. Planning has a real-time budget a tick, so a busy machine takes more of them.
    /// </summary>
    private const int MaxTicks = 1800;

    private const int TicksPerLook = 3;

    /// <summary>
    ///     How long one that has lost sight of the hostile on its way may stand about, in ticks: 2s. Planning takes a fraction of a
    ///         second; a hunt's watch takes <c>NpcSquadTacticsSettings.WatchTime</c>, which the test checks is longer.
    /// </summary>
    private const int MaxStillTicks = 60;

    /// <summary>
    ///     How far it has to get between two looks to be walking, in tiles: a tenth of a walk.
    /// </summary>
    private const float StillDistance = 0.04f;

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";

    /// <summary>
    ///     One operative, as of the last look at it.
    /// </summary>
    private sealed class Watched
    {
        public required EntityUid Uid;
        public required Vector2 Position;
        public int StillTicks;
        public int LongestStillTicks;
        public bool Fired;
    }

    /// <param name="operatives">How many of them: one on its own, or a squad.</param>
    /// <param name="doorwayY">Where the doorway is: the glass is at 0.</param>
    /// <param name="hostileY">Where the hostile is. Off to one side, the way to the doorway crosses the line of sight through the
    ///     glass, and comes out of it again: lost a second time.</param>
    [Test]
    public async Task TestGoesOnRoundWhenTheWayLosesSight(
        [Values(Turret, NanoTrasenMob)] string hostile,
        [Values(1, 2)] int operatives,
        [Values(2, 6)] int doorwayY,
        [Values(-3, 0)] int hostileY)
    {
        Assert.That(new NpcSquadTacticsSettings().WatchTime.TotalSeconds * Server.Timing.TickRate, Is.GreaterThan(MaxStillTicks),
            "the test cannot tell a watch from a moment's thought");

        var (entManager, gridUid, hostileUid) = await SetUp(hostile, doorwayY, hostileY);
        var watched = await SpawnOperatives(entManager, gridUid, hostileUid, operatives, -hostileY);
        var log = new StringBuilder();

        for (var tick = 0; tick < MaxTicks && !watched.Any(operative => operative.Fired); tick += TicksPerLook)
        {
            await Pair.RunTicksSync(TicksPerLook);
            await Server.WaitPost(() =>
            {
                foreach (var operative in watched)
                    Look(entManager, operative, hostileUid, tick, log);
            });
        }

        var fired = watched.Any(operative => operative.Fired);
        var longestStillTicks = watched.Max(operative => operative.LongestStillTicks);
        if (!fired || longestStillTicks > MaxStillTicks)
            TestContext.Out.WriteLine(log.ToString());

        Assert.That(fired, "someone should have got to a shot at the hostile");
        Assert.That(longestStillTicks, Is.LessThanOrEqualTo(MaxStillTicks), "stood about, out of sight of it, rather than go on to the doorway");
    }

    /// <summary>
    ///     Counts how long <paramref name="operative"/> has stood still without the hostile it has seen in sight, and notes what it
    ///         is doing.
    /// </summary>
    private static void Look(IEntityManager entManager, Watched operative, EntityUid hostileUid, int tick, StringBuilder log)
    {
        var uid = operative.Uid;
        var position = entManager.GetComponent<TransformComponent>(uid).LocalPosition;
        var hasContact = entManager.System<NpcPerceptionSystem>().TryGetContact(uid, hostileUid, out var contact);
        var still = hasContact && contact.State == NpcContactState.Lost && (position - operative.Position).Length() < StillDistance;

        operative.Position = position;
        operative.StillTicks = still ? operative.StillTicks + TicksPerLook : 0;
        operative.LongestStillTicks = Math.Max(operative.LongestStillTicks, operative.StillTicks);
        operative.Fired = entManager.TryGetComponent<NpcRecentShooterComponent>(uid, out var shooterComponent) && shooterComponent.LastShotAt > TimeSpan.Zero;

        var plan = entManager.GetComponent<HTNComponent>(uid).Plan;
        var branches = plan == null ? "" : string.Join(",", plan.BranchTraversalRecord);
        var order = entManager.System<NpcSquadOrderSystem>().TryGetOrder(uid, out var found) ? found.Kind.ToString() : "-";
        log.AppendLine($"+{tick} {uid}: {position:0.0} {(hasContact ? contact.State : null)} order {order} [{branches}] {plan?.CurrentOperator.GetType().Name}");
    }

    /// <summary>
    ///     A wall across the grid at x = 0, with a glass firelock in it that stays shut and an open doorway, and a hostile that
    ///         cannot be hurt beyond it.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid GridUid, EntityUid HostileUid)> SetUp(string hostile, int doorwayY, int hostileY)
    {
        if (!Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var (_, gridUid) = await SetUpGrid(Pair, new Vector2i(-10, -9), new Vector2i(10, 9));
        EntityUid hostileUid = default;

        await Server.WaitPost(() =>
        {
            GiveGravity(entManager, gridUid);

            for (var y = -9; y <= 9; y++)
            {
                if (y != 0 && y != doorwayY)
                    SpawnAt(entManager, "WallSolid", gridUid, 0, y);
            }

            // Held shut: without its airtight body, the firelock system does not read the pressure back from the air.
            var firelockUid = SpawnPoweredDoorAt(entManager, "FirelockGlass", gridUid, 0, 0);
            entManager.System<SharedDoorSystem>().StartClosing(firelockUid);
            entManager.GetComponent<FirelockComponent>(firelockUid).Pressure = true;
            entManager.RemoveComponent<AirtightComponent>(firelockUid);

            hostileUid = SpawnAt(entManager, hostile, gridUid, 5, hostileY);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(hostileUid);
        });

        await WaitForNavmeshSettled(Pair, gridUid);
        return (entManager, gridUid, hostileUid);
    }

    /// <summary>
    ///     Operatives one behind the other on the near side, level with <paramref name="y"/>, that cannot be hurt and have nothing
    ///         to force the firelock with. In the middle of a fight, so that they peek as well (<c>peek.yml</c>).
    /// </summary>
    private async Task<List<Watched>> SpawnOperatives(IEntityManager entManager, EntityUid gridUid, EntityUid hostileUid, int count, int y)
    {
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < count; i++)
                SpawnAt(entManager, Operative, gridUid, -5 - i, y);
        });
        await Pair.RunTicksSync(1); // the spawner makes the operative

        var watched = new List<Watched>();
        await Server.WaitAssertion(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.GridUid != gridUid || uid == hostileUid)
                    continue;

                entManager.System<SharedGodmodeSystem>().EnableGodmode(uid);
                entManager.GetComponent<HTNComponent>(uid).Blackboard
                    .SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { "OpInCombat" });
                watched.Add(new Watched { Uid = uid, Position = transformComponent.LocalPosition });
            }

            Assert.That(watched, Has.Count.EqualTo(count));

            foreach (var toolUid in watched.SelectMany(operative => GetContained(entManager, operative.Uid)).Where(uid => entManager.HasComponent<PryingComponent>(uid)).ToList())
                entManager.DeleteEntity(toolUid);
        });

        return watched;
    }

    private static IEnumerable<EntityUid> GetContained(IEntityManager entManager, EntityUid uid)
    {
        if (!entManager.TryGetComponent<ContainerManagerComponent>(uid, out var containerManagerComponent))
            yield break;

        foreach (var insideUid in containerManagerComponent.Containers.Values.SelectMany(container => container.ContainedEntities))
        {
            yield return insideUid;

            foreach (var deeperUid in GetContained(entManager, insideUid))
                yield return deeperUid;
        }
    }
}
