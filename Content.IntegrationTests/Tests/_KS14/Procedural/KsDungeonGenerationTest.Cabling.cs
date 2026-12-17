#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared.Procedural;
using Content.Shared.Procedural.PostGeneration;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsDungeonGenerationTest
{
    /// <summary>
    ///     With <see cref="AutoCablingDunGen.KsCentreCorridors"/> on, the cable in the corridors keeps further from the
    ///         walls than with it off, on the same seed.
    /// </summary>
    [Test]
    public async Task CentredCorridorCableSitsFurtherFromTheWalls()
    {
        var config = SProtoMan.Index(_sealedExperiment);
        var layer = config.Layers.OfType<AutoCablingDunGen>().First();
        Assert.That(layer.KsCentreCorridors, Is.True, "the raid config does not opt in");

        foreach (var seed in Seeds)
        {
            var centred = 0d;
            var plain = 0d;
            await Generate(config, seed, isSealed: true, inspect: (mapUid, dungeons) => centred = GetMeanCorridorCableWallDistance(mapUid, dungeons, layer.Entity));
            layer.KsCentreCorridors = false;
            try
            {
                await Generate(config, seed, isSealed: true, inspect: (mapUid, dungeons) => plain = GetMeanCorridorCableWallDistance(mapUid, dungeons, layer.Entity));
            }
            finally
            {
                layer.KsCentreCorridors = true;
            }

            Assert.That(centred, Is.GreaterThan(plain), $"seed {seed}: centred cable is no further from the walls than plain ({centred} against {plain})");
        }
    }

    private double GetMeanCorridorCableWallDistance(EntityUid mapUid, List<Dungeon> dungeons, EntProtoId cable)
    {
        var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
        var mapSystem = Server.System<MapSystem>();
        var corridors = dungeons.SelectMany(dungeon => dungeon.CorridorTiles).ToHashSet();
        var distances = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        var offsets = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) };

        foreach (var tile in corridors)
        {
            if (!CanStand(mapUid, grid, tile))
                continue;

            if (offsets.Any(offset => !CanStand(mapUid, grid, tile + offset)))
            {
                distances[tile] = 1;
                queue.Enqueue(tile);
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in offsets)
            {
                var next = tile + offset;
                if (corridors.Contains(next) && CanStand(mapUid, grid, next) && distances.TryAdd(next, distances[tile] + 1))
                    queue.Enqueue(next);
            }
        }

        var sum = 0;
        var count = 0;
        foreach (var tile in corridors)
        {
            var anchored = mapSystem.GetAnchoredEntities(mapUid, grid, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(anchoredUid.Value).EntityPrototype?.ID != cable.Id || !distances.TryGetValue(tile, out var distance))
                    continue;

                sum += distance;
                count++;
            }
        }

        Assert.That(count, Is.GreaterThan(0), "no corridor cable was laid");
        return (double) sum / count;
    }
}
