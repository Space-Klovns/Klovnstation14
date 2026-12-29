using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Voices;
using Content.Server.Atmos.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Damage.Systems;
using Content.Shared.Dataset;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Prying.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Live operatives on either side of a service counter in a wall: a glass firelock held shut by a pressure difference, a
///         reinforced table and two windoors facing opposite ways, on one tile. They see each other through it.
/// </summary>
public sealed class KsOperativeCounterTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
# Nothing of its own to do, so that it goes where the test sends it.
- type: htnCompound
  id: KsOperativeCounterTestStand
  branches:
  - tasks:
    - !type:HTNPrimitiveTask
      operator: !type:StaticWaitOperator
        key: KsOperativeCounterTestWait
";

    private const string WithAccess = "KsRandomHumanoidSpawnerOperativeRedacted";
    private const string WithoutAccess = "KsRandomHumanoidSpawnerOperativeSynArmedPistol";

    private readonly List<EntityUid> _counterDoors = new();

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";
    private readonly ProtoId<HTNCompoundPrototype> _shutOut = "KsOperativeShutOutCompound";
    private readonly ProtoId<LocalizedDatasetPrototype> _contactLines = "KsOperativeContact";

    /// <summary>
    ///     One whose access opens every door on the counter opens them and has a shot through, or climbs over, rather than
    ///         stand calling the other one out. Then, with nobody left to shoot, it walks across: by hand, over the table.
    /// </summary>
    [Test]
    public async Task TestOperativeWithAccessGetsAcross()
    {
        var (entManager, gridUid) = await SetUp();
        await Pair.Server.WaitPost(() =>
        {
            // The two shoot at each other across them, and they are to be shut again after.
            foreach (var doorUid in _counterDoors)
            {
                entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(doorUid);
            }

            SpawnAt(entManager, WithAccess, gridUid, -5, 0);
            SpawnAt(entManager, WithoutAccess, gridUid, 5, 0);
        });
        await Pair.RunTicksSync(1);

        var operatives = new List<EntityUid>();
        await Pair.Server.WaitPost(() => operatives = GetOperatives(entManager, gridUid));
        Assert.That(operatives, Has.Count.EqualTo(2));

        var lineOfFireSystem = entManager.System<NpcLineOfFireSystem>();
        Assert.That(await WaitUntil(() => lineOfFireSystem.HasLineOfFire(operatives[0], operatives[1], 20f)), "it should have opened the doors");

        await Pair.Server.WaitPost(() =>
        {
            entManager.DeleteEntity(operatives[1]);

            foreach (var doorUid in _counterDoors)
            {
                entManager.System<SharedDoorSystem>().StartClosing(doorUid);
            }

            entManager.System<SharedTransformSystem>().SetCoordinates(operatives[0], new EntityCoordinates(gridUid, new Vector2(-4.5f, 0.5f)));
            var htnComponent = entManager.GetComponent<HTNComponent>(operatives[0]);
            htnComponent.Blackboard.SetValue("KsOperativeCounterTestWait", 600f);
            htnComponent.RootTask = new HTNCompoundTask { Task = "KsOperativeCounterTestStand" };
            entManager.System<HTNSystem>().Replan(htnComponent);
        });

        // The doors shutting, and the navmesh with them
        await Pair.RunSeconds(5f);
        await Pair.Server.WaitPost(() =>
        {
            var steeringComponent = entManager.System<NPCSteeringSystem>().Register(operatives[0], new EntityCoordinates(gridUid, new Vector2(4.5f, 0.5f)));
            steeringComponent.Flags = entManager.System<PathfindingSystem>().GetFlags(operatives[0]);
        });

        var crossed = await WaitUntil(() => entManager.GetComponent<TransformComponent>(operatives[0]).LocalPosition.X > 1.5f);
        Assert.That(crossed, $"it should have opened the doors and climbed the table; it is at {entManager.GetComponent<TransformComponent>(operatives[0]).LocalPosition}, steering {entManager.GetComponentOrNull<Content.Server.NPC.Components.NPCSteeringComponent>(operatives[0])?.Status}");
    }

    private async Task<bool> WaitUntil(Func<bool> condition)
    {
        var met = false;
        for (var i = 0; i < 60 && !met; i++)
        {
            await Pair.RunSeconds(1f);
            await Pair.Server.WaitPost(() => met = condition());
        }

        return met;
    }

    /// <summary>
    ///     One with neither access nor tools has no shot and no way across: it goes out of the hostile's sight rather than
    ///         stand at the glass in front of it, and calls it out once each time it comes into sight, not over and over.
    /// </summary>
    [Test]
    public async Task TestOperativeWithNoWayTakesCover()
    {
        if (!Pair.Server.ResolveDependency<IPrototypeManager>().HasIndex(_shutOut))
            Assert.Ignore("the operatives here do not take cover from what they cannot reach");

        var (entManager, gridUid) = await SetUp();
        var (hostileUid, operativeUid) = await SpawnShutOut(entManager, gridUid);

        const int seconds = 40;
        var (sightings, inSight, tookCover) = await WatchForCover(entManager, operativeUid, hostileUid, seconds);

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(sightings, Is.Not.Empty, "the test needs it to see the hostile");
            Assert.That(tookCover, Is.True, "it should go for cover from a hostile it can do nothing about");
            Assert.That(inSight, Is.LessThan(seconds / 2), "it should not spend its time in full view of a hostile it can do nothing about");
            Assert.That(CountContactLines(entManager, operativeUid), Is.LessThanOrEqualTo(sightings.Count), "one line for each time it came into sight");
        });
    }

    /// <summary>
    ///     An operative that can neither open nor force what is between it and a hostile that cannot be hurt.
    /// </summary>
    private async Task<(EntityUid Hostile, EntityUid Operative)> SpawnShutOut(IEntityManager entManager, EntityUid gridUid)
    {
        EntityUid hostileUid = default, operativeUid = default;

        await Pair.Server.WaitPost(() =>
        {
            hostileUid = SpawnAt(entManager, NanoTrasenMob, gridUid, -3, 0);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(hostileUid);
            SpawnAt(entManager, WithoutAccess, gridUid, 5, 0);
        });
        await Pair.RunTicksSync(1);

        await Pair.Server.WaitPost(() =>
        {
            operativeUid = GetOperatives(entManager, gridUid).Single(uid => uid != hostileUid);
            foreach (var toolUid in GetContained(entManager, operativeUid).Where(uid => entManager.HasComponent<PryingComponent>(uid)).ToList())
            {
                entManager.DeleteEntity(toolUid);
            }

            entManager.System<KsNpcSpeechProbeSystem>().Lines.Clear();
        });

        return (hostileUid, operativeUid);
    }

    /// <summary>
    ///     Watches the operative: each time the hostile came into its sight, how many of the seconds it was still in sight
    ///         at the end of, and whether it ever planned to take cover.
    /// </summary>
    private async Task<(HashSet<TimeSpan> Sightings, int InSight, bool TookCover)> WatchForCover(IEntityManager entManager,
        EntityUid operativeUid,
        EntityUid hostileUid,
        int seconds)
    {
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var sightings = new HashSet<TimeSpan>();
        var inSight = 0;

        // Its plan says what it is doing: out of sight now and then it would be by wandering off, too.
        var shutOutTasks = Pair.Server.ResolveDependency<IPrototypeManager>().Index(_shutOut).Branches
            .SelectMany(branch => branch.Tasks)
            .OfType<HTNPrimitiveTask>()
            .ToHashSet();
        var tookCover = false;

        for (var i = 0; i < seconds; i++)
        {
            // A plan may last only a moment, so far more often than the sightings are counted.
            for (var look = 0; look < 15; look++)
            {
                await Pair.RunSeconds(1f / 15f);
                await Pair.Server.WaitPost(() =>
                    tookCover |= entManager.GetComponent<HTNComponent>(operativeUid).Plan is { } plan && plan.Tasks.Any(shutOutTasks.Contains));
            }

            await Pair.Server.WaitPost(() =>
            {
                if (!perceptionSystem.TryGetContact(operativeUid, hostileUid, out var contact))
                    return;

                sightings.Add(contact.FirstSeen);
                if (contact.State == NpcContactState.Visible)
                    inSight++;
            });
        }

        return (sightings, inSight, tookCover);
    }

    private int CountContactLines(IEntityManager entManager, EntityUid operativeUid)
    {
        var prototypeManager = Pair.Server.ResolveDependency<IPrototypeManager>();
        var localizationManager = Pair.Server.ResolveDependency<ILocalizationManager>();
        var lineSet = entManager.System<NpcVoiceSystem>().ResolveLineSet(operativeUid, _contactLines);
        var lines = prototypeManager.Index(lineSet).Values.Select(line => localizationManager.GetString(line)).ToHashSet();

        return entManager.System<KsNpcSpeechProbeSystem>().Lines.Count(line => line.Source == operativeUid && lines.Contains(line.Message));
    }

    /// <summary>
    ///     The operatives on the grid, leftmost first, none of whom can be hurt: these tests are about where they go.
    /// </summary>
    private static List<EntityUid> GetOperatives(IEntityManager entManager, EntityUid gridUid)
    {
        var operatives = new List<EntityUid>();
        var query = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid != gridUid)
                continue;

            entManager.System<SharedGodmodeSystem>().EnableGodmode(uid);
            operatives.Add(uid);
        }

        return operatives.OrderBy(uid => entManager.GetComponent<TransformComponent>(uid).LocalPosition.X).ToList();
    }

    private static IEnumerable<EntityUid> GetContained(IEntityManager entManager, EntityUid uid)
    {
        if (!entManager.TryGetComponent<ContainerManagerComponent>(uid, out var containerManagerComponent))
            yield break;

        foreach (var container in containerManagerComponent.Containers.Values)
        {
            foreach (var insideUid in container.ContainedEntities)
            {
                yield return insideUid;

                foreach (var deeperUid in GetContained(entManager, insideUid))
                {
                    yield return deeperUid;
                }
            }
        }
    }

    /// <summary>
    ///     A wall across the grid at x = 0 with the counter in it, at y = 0, the only way through.
    /// </summary>
    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUp()
    {
        if (!Pair.Server.ResolveDependency<IPrototypeManager>().HasIndex(_operativeRoot))
            Assert.Ignore("the operatives are not here to test");

        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        _counterDoors.Clear();

        await Pair.Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-10, -9), new Vector2i(10, 9)).Owner;
            GiveGravity(entManager, gridUid);

            for (var y = -9; y <= 9; y++)
            {
                if (y != 0)
                    SpawnAt(entManager, "WallSolid", gridUid, 0, y);
            }

            // Somewhere to be out of sight, each side
            foreach (var x in new[] { -5, 5 })
            {
                for (var y = 3; y <= 5; y++)
                {
                    SpawnAt(entManager, "WallSolid", gridUid, x, y);
                }
            }

            SpawnAt(entManager, "TableReinforced", gridUid, 0, 0);
            SpawnFacing(entManager, "Windoor", gridUid, -90);
            SpawnFacing(entManager, "WindoorHydroponicsLocked", gridUid, 90);

            // Held shut: without its airtight body, the firelock system does not read the pressure back from the air.
            var firelockUid = SpawnPoweredDoorAt(entManager, "FirelockGlass", gridUid, 0, 0);
            entManager.System<SharedDoorSystem>().StartClosing(firelockUid);
            entManager.GetComponent<FirelockComponent>(firelockUid).Pressure = true;
            entManager.RemoveComponent<AirtightComponent>(firelockUid);
            _counterDoors.Add(firelockUid);
        });

        await WaitForNavmeshSettled(Pair, gridUid);
        return (entManager, gridUid);
    }

    private void SpawnFacing(IEntityManager entManager, string prototype, EntityUid gridUid, double degrees)
    {
        var doorUid = SpawnPoweredDoorAt(entManager, prototype, gridUid, 0, 0);
        entManager.System<SharedTransformSystem>().SetLocalRotation(doorUid, Angle.FromDegrees(degrees));
        _counterDoors.Add(doorUid);
    }
}
