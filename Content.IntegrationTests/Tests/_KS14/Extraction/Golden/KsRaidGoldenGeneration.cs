#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Content.Server._KS14.Extraction.Dressing;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Security;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Procedural;
using Content.Server.Shuttles.Systems;
using Content.Shared._KS14.Extraction;
using Content.Shared.Tiles;
using Robust.Server.GameObjects;
using Robust.Shared.CPUJob.JobQueues.Queues;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Golden;

/// <summary>
///     Makes golden snapshots: a theme's dungeon alone, and a whole raid through the real
///         <see cref="KsRaidGenerationJob"/> (the job as <see cref="KsRaidGenerationSystem"/> builds it, driven by a
///         queue of its own one pump a tick, without a rule, so the map stays paused and nothing on it moves).
/// </summary>
public static class KsRaidGoldenGeneration
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicks = 40000;

    // The job's slice: the generation system's is 2 ms of the clock, which would make the draws depend on the machine.
    private const double JobTime = 3600; // never sliced by the clock: where a slice ends would change which draws interleave

    public static async Task<KsRaidGoldenSnapshot> SnapshotDungeon(TestPair pair, KsRaidThemePrototype theme, int seed)
    {
        var (mapUid, grid, dungeons, _) = await KsRaidTestHelpers.GenerateDungeon(pair, theme, seed, MaxTicks);

        var snapshot = new KsRaidGoldenSnapshot();
        await pair.Server.WaitPost(() =>
        {
            snapshot.AddSection("dungeon", KsRaidGoldenCapture.DungeonLines(dungeons));
            AddMapSections(pair, snapshot, mapUid, (mapUid, grid), generatedOnly: false);
            pair.Server.EntMan.DeleteEntity(mapUid);
        });

        return snapshot;
    }

    /// <summary>
    ///     The raid the job makes from <paramref name="seed"/>, or a snapshot of nothing if every attempt was discarded.
    /// </summary>
    public static async Task<KsRaidGoldenSnapshot> SnapshotRaid(TestPair pair, KsRaidThemePrototype theme, EntProtoId extractionPoint, int seed)
    {
        var job = await RunJob(pair, theme, extractionPoint, seed);

        var snapshot = new KsRaidGoldenSnapshot();
        await pair.Server.WaitPost(() =>
        {
            if (job.Result is not { } mapUid)
            {
                snapshot.AddSection("discarded", new List<string> { "no raid map" });
                return;
            }

            var raidMap = pair.Server.EntMan.GetComponent<KsRaidMapComponent>(mapUid);
            var grid = pair.Server.EntMan.GetComponent<MapGridComponent>(raidMap.GridUid);
            snapshot.AddSection("layout", KsRaidGoldenCapture.LayoutLines(raidMap));
            AddMapSections(pair, snapshot, mapUid, (raidMap.GridUid, grid), generatedOnly: true);
            pair.Server.EntMan.DeleteEntity(mapUid);
        });

        return snapshot;
    }

    /// <summary>
    ///     The raid map the job makes from <paramref name="seed"/>, as the golden test makes it, or null if every attempt
    ///         was discarded. The caller deletes the map.
    /// </summary>
    public static async Task<EntityUid?> GenerateRaid(TestPair pair, KsRaidThemePrototype theme, EntProtoId extractionPoint, int seed)
    {
        return (await RunJob(pair, theme, extractionPoint, seed)).Result;
    }

    private static void AddMapSections(TestPair pair, KsRaidGoldenSnapshot snapshot, EntityUid mapUid, Entity<MapGridComponent> grid, bool generatedOnly)
    {
        var entityManager = pair.Server.EntMan;
        snapshot.AddSection("tiles", KsRaidGoldenCapture.TileLines(entityManager, grid, pair.Server.ResolveDependency<ITileDefinitionManager>()));
        snapshot.AddSection("entities", KsRaidGoldenCapture.EntityLines(entityManager, mapUid, grid.Owner, generatedOnly));
    }

    public static async Task<KsRaidGenerationJob> RunJob(TestPair pair, KsRaidThemePrototype theme, EntProtoId extractionPoint, int seed)
    {
        var server = pair.Server;
        var entityManager = server.EntMan;
        var tickGate = new object();
        TaskCompletionSource? nextTick = null;
        Task NextTick()
        {
            lock (tickGate)
                return (nextTick ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }

        var queue = new JobQueue(JobTime);
        KsRaidGenerationJob? job = null;
        await server.WaitPost(() =>
        {
            // Spawners and loadouts in the maps and gear draw from the shared random, not the seed's stream: pin it too.
            server.ResolveDependency<Robust.Shared.Random.IRobustRandom>().SetSeed(seed);
            job = new KsRaidGenerationJob(
                JobTime,
                entityManager,
                server.ProtoMan,
                server.ResolveDependency<ILocalizationManager>(),
                server.ResolveDependency<ILogManager>().GetSawmill("raid-golden"),
                entityManager.System<SharedMapSystem>(),
                entityManager.System<MetaDataSystem>(),
                entityManager.System<AtmosphereSystem>(),
                entityManager.System<DungeonSystem>(),
                entityManager.System<ShuttleSystem>(),
                entityManager.System<ProtectedGridSystem>(),
                entityManager.System<KsRaidLayoutSystem>(),
                entityManager.System<KsRaidPopulationSystem>(),
                entityManager.System<KsRaidPowerSystem>(),
                entityManager.System<KsRaidSecuritySystem>(),
                entityManager.System<KsRaidHazardSystem>(),
                entityManager.System<KsRaidBreachSystem>(),
                entityManager.System<KsRaidFootprintSystem>(),
                entityManager.System<KsRaidGrimeSystem>(),
                entityManager.System<Content.Server._KS14.Extraction.Doors.KsRaidDoorSystem>(),
                entityManager.System<KsRaidWallMountSystem>(),
                entityManager.System<Content.Server._KS14.Extraction.Exits.KsRaidExitCargoSystem>(),
                NextTick,
                EntityUid.Invalid,
                theme.ID,
                requests => entityManager.System<KsRaidGenerationSystem>().GetDungeonConfig(theme, requests),
                extractionPoint,
                seed,
                0,
                CancellationToken.None,
                dungeonTimeSlice: false);
            queue.EnqueueJob(job);
        });

        for (var tick = 0; tick < MaxTicks && job!.Status != Robust.Shared.CPUJob.JobQueues.JobStatus.Finished; tick++)
        {
            await server.WaitPost(() =>
            {
                TaskCompletionSource? waiting;
                lock (tickGate)
                {
                    waiting = nextTick;
                    nextTick = null;
                }

                waiting?.TrySetResult();
                queue.Process();
            });
            await pair.RunTicksSync(1);
        }

        Assert.That(job!.Status, Is.EqualTo(Robust.Shared.CPUJob.JobQueues.JobStatus.Finished), $"{theme.ID} seed {seed}: the raid was not generated in {MaxTicks} ticks");
        Assert.That(job.Exception, Is.Null, $"{theme.ID} seed {seed}: the job threw");
        return job;
    }
}
