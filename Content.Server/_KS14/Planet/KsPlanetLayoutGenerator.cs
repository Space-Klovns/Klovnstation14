using System.Linq;
using System.Threading;
using Content.Shared._KS14.Planet;
using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Lays out a planet. Everything the prototype refers to is resolved and copied in the constructor, on the main
///         thread; <see cref="Generate"/> then touches nothing shared, so it can run on a worker thread.
/// </summary>
/// <remarks>
///     <para>The passes, in order: tiles, rivers, barrier entities (rock), clearing around grids, ruins, connectivity,
///         the distance to barriers, the remaining entities (flora), markers.</para>
///     <para>Indices wrap when the planet does, so every pass treats the far edge as next to the near one.</para>
/// </remarks>
public sealed class KsPlanetLayoutGenerator
{
    [Flags]
    private enum TileFlags : byte
    {
        None = 0,

        /// <summary>
        ///     Can't be walked through: rock, a river with something in it.
        /// </summary>
        Blocking = 1 << 0,

        /// <summary>
        ///     Flora and mobs keep their distance from it.
        /// </summary>
        Barrier = 1 << 1,

        /// <summary>
        ///     Kept clear for a grid or a ruin.
        /// </summary>
        Reserved = 1 << 2,

        RiverCore = 1 << 3,

        /// <summary>
        ///     A marker already went here.
        /// </summary>
        Occupied = 1 << 4,

        Visited = 1 << 5,
    }

    private sealed record TileLayer(KsPlanetNoise Noise, float Threshold, bool Invert, byte Tile, HashSet<byte> Allowed);

    private sealed record River(
        KsPlanetNoise Noise,
        float CoreThreshold,
        float BankThreshold,
        byte? BankTile,
        byte? CoreTile,
        byte CoreEntity,
        KsPlanetNoise? Crossing,
        float CrossingThreshold,
        HashSet<byte> Allowed,
        HashSet<byte> ClearTiles,
        int ClearRadius);

    private sealed record EntityLayer(
        int Salt,
        KsPlanetNoise Noise,
        float Threshold,
        bool Invert,
        float Density,
        float EdgeFalloff,
        bool Barrier,
        int MinBarrierDistance,
        int BarrierFalloff,
        byte[] Entities,
        HashSet<byte> Allowed);

    private sealed record Marker(
        int Salt,
        Dictionary<byte, byte> Mask,
        EntProtoId? Prototype,
        int Groups,
        int MinGroup,
        int MaxGroup,
        float Radius,
        int MinBarrierDistance,
        int MinStationDistance);

    private sealed record Ruin(ProtoId<KsPlanetRuinPrototype> Id, Vector2i Footprint, int MinDistance, int MaxDistance);

    private const byte NoEntity = 0;
    private const int RuinMargin = 4;
    private const int PlacementTries = 40;

    private readonly int _width;
    private readonly int _height;
    private readonly bool _wrap;
    private readonly int _seed;
    private readonly Vector2i _origin;

    private readonly byte _baseTile;
    private readonly List<TileLayer> _tileLayers = new();
    private readonly List<River> _rivers = new();
    private readonly List<EntityLayer> _entityLayers = new();
    private readonly HashSet<byte> _barrierTiles = new();
    private readonly bool _ensureConnectivity;
    private readonly int _minRegionSize;
    private readonly List<Marker> _markers = new();
    private readonly int _stationClearance;
    private readonly int _seamClearance;
    private readonly List<(Ruin Ruin, float Weight)> _ruins = new();
    private readonly int _minRuins;
    private readonly int _maxRuins;

    /// <summary>
    ///     Grids on the map at generation, in array indices (they may run past the planet on a small one).
    /// </summary>
    private readonly List<Box2i> _footprints = new();

    private readonly List<int> _tilePalette = new();
    private readonly Dictionary<int, byte> _tileLookup = new();
    private readonly List<EntProtoId?> _entityPalette = new() { null };
    private readonly Dictionary<EntProtoId, byte> _entityLookup = new();

    private byte[] _tiles = default!;
    private byte[] _entities = default!;
    private TileFlags[] _flags = default!;
    private byte[] _barrierDistance = default!;

    /// <summary>
    ///     What a river's core reverts to when a crossing is cut through it.
    /// </summary>
    private readonly Dictionary<int, byte> _coreBank = new();

    public KsPlanetLayoutGenerator(
        KsPlanetPrototype proto,
        int seed,
        IEnumerable<Box2i> footprints,
        IPrototypeManager prototypes,
        ITileDefinitionManager tileDefinitions,
        ISerializationManager serialization)
    {
        _width = proto.Size.X;
        _height = proto.Size.Y;
        _wrap = proto.Wrap;
        _seed = seed;
        _origin = new Vector2i(-_width / 2, -_height / 2);

        KsPlanetNoise Noise(Robust.Shared.Noise.FastNoiseLite noise) =>
            new(noise, seed, _width, _height, _wrap, proto.SeamBlend, serialization);

        byte Tile(ProtoId<ContentTileDefinition> id)
        {
            var tileId = tileDefinitions[id].TileId;

            if (_tileLookup.TryGetValue(tileId, out var index))
                return index;

            if (_tilePalette.Count > byte.MaxValue)
                throw new InvalidOperationException($"Planet {proto.ID} uses more than 256 tiles");

            index = (byte) _tilePalette.Count;
            _tilePalette.Add(tileId);
            _tileLookup[tileId] = index;
            return index;
        }

        HashSet<byte> Tiles(List<ProtoId<ContentTileDefinition>> ids) => ids.Select(Tile).ToHashSet();

        // First, so that it is KsPlanetLayout.BaseTileIndex.
        _baseTile = Tile(proto.BaseTile);

        foreach (var layer in proto.Tiles)
        {
            _tileLayers.Add(new TileLayer(Noise(layer.Noise),
                layer.Threshold,
                layer.Invert,
                Tile(layer.Tile),
                Tiles(layer.AllowedTiles)));
        }

        foreach (var river in proto.Rivers)
        {
            _rivers.Add(new River(Noise(river.Noise),
                river.CoreThreshold,
                river.BankThreshold,
                river.BankTile is { } bank ? Tile(bank) : null,
                river.CoreTile is { } core ? Tile(core) : null,
                river.CoreEntity is { } coreEntity ? Entity(coreEntity) : NoEntity,
                river.CrossingNoise is { } crossing ? Noise(crossing) : null,
                river.CrossingThreshold,
                Tiles(river.AllowedTiles),
                Tiles(river.ClearTiles),
                river.ClearRadius));
        }

        var salt = 0;

        foreach (var layer in proto.Entities)
        {
            if (layer.Barrier && layer.MinBarrierDistance > 0)
                throw new InvalidOperationException($"Planet {proto.ID} has a barrier layer keeping away from barriers");

            _entityLayers.Add(new EntityLayer(++salt,
                Noise(layer.Noise),
                layer.Threshold,
                layer.Invert,
                layer.Density,
                layer.EdgeFalloff,
                layer.Barrier,
                layer.MinBarrierDistance,
                layer.BarrierFalloff,
                layer.Entities.Select(Entity).ToArray(),
                Tiles(layer.AllowedTiles)));
        }

        foreach (var tile in proto.BarrierTiles)
        {
            _barrierTiles.Add(Tile(tile));
        }

        _ensureConnectivity = proto.EnsureConnectivity;
        _minRegionSize = proto.MinRegionSize;
        _stationClearance = proto.StationClearance;
        _seamClearance = proto.SeamClearance;

        foreach (var marker in proto.Markers)
        {
            var layer = prototypes.Index(marker.Layer);
            var mask = new Dictionary<byte, byte>();

            foreach (var (from, to) in layer.EntityMask)
            {
                mask[Entity(from)] = Entity(to);
            }

            // Same density as the biome's marker layers: per Size x Size area, one group per Radius x Radius, capped.
            var radius = Math.Max(1f, layer.Radius);
            var perArea = Math.Min(layer.MaxCount, (int) ((layer.Size - radius) * (layer.Size - radius) / (radius * radius)));
            var groups = (int) (perArea * ((float) _width * _height / (layer.Size * layer.Size)));

            _markers.Add(new Marker(++salt,
                mask,
                layer.Prototype is { } prototype ? new EntProtoId(prototype) : (EntProtoId?) null,
                groups,
                layer.MinGroupSize,
                layer.MaxGroupSize,
                radius,
                marker.MinBarrierDistance,
                marker.MinStationDistance ?? proto.MobStationClearance));
        }

        foreach (var (id, weight) in proto.Ruins)
        {
            var ruin = prototypes.Index(id);
            _ruins.Add((new Ruin(id, ruin.Footprint, ruin.MinStationDistance, ruin.MaxStationDistance), weight));
        }

        _minRuins = proto.MinRuins;
        _maxRuins = Math.Max(proto.MinRuins, proto.MaxRuins);

        foreach (var footprint in footprints)
        {
            _footprints.Add(footprint.Translated(-_origin));
        }
    }

    private byte Entity(EntProtoId id)
    {
        if (_entityLookup.TryGetValue(id, out var index))
            return index;

        if (_entityPalette.Count > byte.MaxValue)
            throw new InvalidOperationException("A planet uses more than 255 entity prototypes");

        index = (byte) _entityPalette.Count;
        _entityPalette.Add(id);
        _entityLookup[id] = index;
        return index;
    }

    public KsPlanetLayout Generate(CancellationToken cancel = default)
    {
        var count = _width * _height;
        _tiles = new byte[count];
        _entities = new byte[count];
        _flags = new TileFlags[count];

        LayTiles();
        cancel.ThrowIfCancellationRequested();
        LayRivers();
        cancel.ThrowIfCancellationRequested();
        LayEntities(barrier: true);
        cancel.ThrowIfCancellationRequested();
        ClearSeams();
        ClearFootprints();
        var ruins = PlaceRuins();
        cancel.ThrowIfCancellationRequested();

        if (_ensureConnectivity)
            Connect(cancel);

        cancel.ThrowIfCancellationRequested();
        MeasureBarrierDistance();
        cancel.ThrowIfCancellationRequested();
        LayEntities(barrier: false);
        cancel.ThrowIfCancellationRequested();
        var placements = PlaceMarkers();

        var layout = new KsPlanetLayout(_width,
            _height,
            _wrap,
            _tiles,
            _entities,
            _tilePalette.ToArray(),
            _entityPalette.ToArray(),
            placements,
            ruins);

        // Only the layout is kept.
        _flags = default!;
        _barrierDistance = default!;
        _coreBank.Clear();
        return layout;
    }

    #region Passes

    private void LayTiles()
    {
        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                var tile = _baseTile;

                foreach (var layer in _tileLayers)
                {
                    if (layer.Allowed.Count > 0 && !layer.Allowed.Contains(tile))
                        continue;

                    if (Passes(layer.Noise.Sample(x, y), layer.Threshold, layer.Invert))
                        tile = layer.Tile;
                }

                var index = y * _width + x;
                _tiles[index] = tile;

                if (_barrierTiles.Contains(tile))
                    _flags[index] |= TileFlags.Barrier;
            }
        }
    }

    private void LayRivers()
    {
        var cores = new List<int>();

        foreach (var river in _rivers)
        {
            cores.Clear();

            for (var y = 0; y < _height; y++)
            {
                for (var x = 0; x < _width; x++)
                {
                    var index = y * _width + x;

                    if (river.Allowed.Count > 0 && !river.Allowed.Contains(_tiles[index]))
                        continue;

                    var value = river.Noise.Sample(x, y);

                    if (value < river.BankThreshold && value < river.CoreThreshold)
                        continue;

                    var bank = river.BankTile ?? _tiles[index];

                    if (value >= river.BankThreshold)
                        SetTile(index, bank);

                    if (value < river.CoreThreshold)
                        continue;

                    if (river.Crossing != null && river.Crossing.Sample(x, y) >= river.CrossingThreshold)
                        continue;

                    if (river.CoreTile is { } core)
                        SetTile(index, core);

                    if (river.CoreEntity == NoEntity)
                        continue;

                    _entities[index] = river.CoreEntity;
                    _flags[index] |= TileFlags.Blocking | TileFlags.Barrier | TileFlags.RiverCore;
                    _coreBank[index] = bank;
                    cores.Add(index);
                }
            }

            if (river.ClearRadius > 0 && river.ClearTiles.Count > 0)
                ClearAroundRiver(river, cores);
        }
    }

    /// <summary>
    ///     Turns the river's <see cref="River.ClearTiles"/> back to the base tile within its clear radius of its core,
    ///         under the core included, so that a crossing cut through it later isn't one of them either.
    /// </summary>
    private void ClearAroundRiver(River river, List<int> cores)
    {
        var distance = new Dictionary<int, int>();
        var frontier = new List<int>();

        foreach (var core in cores)
        {
            distance[core] = 0;
            frontier.Add(core);
        }

        Span<int> neighbours = stackalloc int[4];

        for (var i = 0; i < frontier.Count; i++)
        {
            var index = frontier[i];
            var steps = distance[index];

            if (river.ClearTiles.Contains(_tiles[index]))
                SetTile(index, _baseTile);

            if (_coreBank.TryGetValue(index, out var bank) && river.ClearTiles.Contains(bank))
                _coreBank[index] = _baseTile;

            if (steps == river.ClearRadius)
                continue;

            var found = Neighbours(index, neighbours);

            for (var dir = 0; dir < found; dir++)
            {
                var neighbour = neighbours[dir];

                if (neighbour < 0 || distance.ContainsKey(neighbour))
                    continue;

                distance[neighbour] = steps + 1;
                frontier.Add(neighbour);
            }
        }
    }

    /// <summary>
    ///     Keeps the rows and columns along a wrapping planet's edges free of anything solid.
    /// </summary>
    private void ClearSeams()
    {
        if (!_wrap || _seamClearance <= 0)
            return;

        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                if (x < _seamClearance || x >= _width - _seamClearance ||
                    y < _seamClearance || y >= _height - _seamClearance)
                {
                    Clear(y * _width + x, reserve: true);
                }
            }
        }
    }

    private void LayEntities(bool barrier)
    {
        foreach (var layer in _entityLayers)
        {
            if (layer.Barrier != barrier)
                continue;

            for (var y = 0; y < _height; y++)
            {
                for (var x = 0; x < _width; x++)
                {
                    var index = y * _width + x;

                    if (_entities[index] != NoEntity ||
                        (_flags[index] & TileFlags.Reserved) != 0 ||
                        layer.Allowed.Count > 0 && !layer.Allowed.Contains(_tiles[index]))
                    {
                        continue;
                    }

                    var value = layer.Noise.Sample(x, y);

                    if (layer.Invert)
                        value = -value;

                    if (value < layer.Threshold)
                        continue;

                    var chance = layer.Density;

                    if (layer.EdgeFalloff > 0f)
                        chance *= Math.Clamp((value - layer.Threshold) / layer.EdgeFalloff, 0f, 1f);

                    if (layer.MinBarrierDistance > 0 || layer.BarrierFalloff > 0)
                    {
                        var distance = _barrierDistance[index] - layer.MinBarrierDistance;

                        if (distance < 0)
                            continue;

                        if (layer.BarrierFalloff > 0)
                            chance *= Math.Min(1f, (distance + 1f) / (layer.BarrierFalloff + 1f));
                    }

                    if (chance < 1f && Hash01(layer.Salt, x, y) >= chance)
                        continue;

                    _entities[index] = layer.Entities.Length == 1
                        ? layer.Entities[0]
                        : layer.Entities[(int) (Hash01(layer.Salt + 1000, x, y) * layer.Entities.Length)];

                    if (barrier)
                        _flags[index] |= TileFlags.Blocking | TileFlags.Barrier;
                }
            }
        }
    }

    /// <summary>
    ///     Clears rock, flora and river from every grid's footprint and the clearance around it, and keeps it clear.
    /// </summary>
    private void ClearFootprints()
    {
        foreach (var footprint in _footprints)
        {
            var box = footprint.Enlarged(_stationClearance);

            for (var y = box.Bottom; y < box.Top; y++)
            {
                for (var x = box.Left; x < box.Right; x++)
                {
                    if (TryIndex(x, y, out var index))
                        Clear(index, reserve: true);
                }
            }
        }
    }

    private List<KsPlanetRuinPlacement> PlaceRuins()
    {
        var placed = new List<KsPlanetRuinPlacement>();

        if (_ruins.Count == 0 || _maxRuins <= 0)
            return placed;

        var random = new Random(_seed ^ 0x5EED21);
        var count = random.Next(_minRuins, _maxRuins + 1);
        var totalWeight = _ruins.Sum(r => r.Weight);

        for (var i = 0; i < count; i++)
        {
            var pick = random.NextSingle() * totalWeight;
            var ruin = _ruins[^1].Ruin;

            foreach (var (candidate, weight) in _ruins)
            {
                pick -= weight;

                if (pick > 0f)
                    continue;

                ruin = candidate;
                break;
            }

            for (var attempt = 0; attempt < PlacementTries * 4; attempt++)
            {
                // Kept wholly inside the planet, so a ruin never straddles a seam.
                var halfX = ruin.Footprint.X / 2 + RuinMargin;
                var halfY = ruin.Footprint.Y / 2 + RuinMargin;

                if (halfX * 2 >= _width || halfY * 2 >= _height)
                    break;

                var centre = new Vector2i(random.Next(halfX, _width - halfX), random.Next(halfY, _height - halfY));
                var distance = StationDistance(centre.X, centre.Y);

                if (distance < ruin.MinDistance || distance > ruin.MaxDistance)
                    continue;

                var box = Box2i.FromDimensions(centre - ruin.Footprint / 2, ruin.Footprint);

                if (AnyReserved(box.Enlarged(RuinMargin)))
                    continue;

                for (var y = box.Bottom; y < box.Top; y++)
                {
                    for (var x = box.Left; x < box.Right; x++)
                    {
                        Clear(y * _width + x, reserve: true);
                    }
                }

                placed.Add(new KsPlanetRuinPlacement(placed.Count,
                    ruin.Id,
                    box.Translated(_origin),
                    centre + _origin,
                    random.Next()));
                break;
            }
        }

        return placed;
    }

    /// <summary>
    ///     Makes every walkable region big enough reachable from the grids, by clearing the cheapest path to it: the one
    ///         through the fewest blocking tiles.
    /// </summary>
    /// <remarks>
    ///     A 0-1 search from the grids' clearings gives every tile the fewest blocking tiles between it and them, and
    ///         the way back. Then every region cut off from the clearings gets the path from its cheapest tile cleared.
    /// </remarks>
    private void Connect(CancellationToken cancel)
    {
        var count = _width * _height;
        var cost = new ushort[count];
        var parent = new byte[count];
        Array.Fill(cost, ushort.MaxValue);

        var current = new List<int>();
        var next = new List<int>();

        foreach (var footprint in _footprints)
        {
            for (var y = footprint.Bottom; y < footprint.Top; y++)
            {
                for (var x = footprint.Left; x < footprint.Right; x++)
                {
                    if (TryIndex(x, y, out var index) && (_flags[index] & TileFlags.Blocking) == 0 && cost[index] != 0)
                    {
                        cost[index] = 0;
                        current.Add(index);
                    }
                }
            }
        }

        // A planet with nothing on it is connected from its middle.
        if (current.Count == 0)
        {
            var middle = (_height / 2) * _width + _width / 2;
            Clear(middle, reserve: false);
            cost[middle] = 0;
            current.Add(middle);
        }

        Span<int> neighbours = stackalloc int[4];
        var level = 0;

        while (current.Count > 0)
        {
            for (var i = 0; i < current.Count; i++)
            {
                var index = current[i];

                if (cost[index] != level)
                    continue;

                var found = Neighbours(index, neighbours);

                for (var dir = 0; dir < found; dir++)
                {
                    var neighbour = neighbours[dir];

                    if (neighbour < 0)
                        continue;

                    var step = (_flags[neighbour] & TileFlags.Blocking) != 0 ? 1 : 0;
                    var newCost = level + step;

                    if (newCost >= cost[neighbour] || newCost >= ushort.MaxValue)
                        continue;

                    cost[neighbour] = (ushort) newCost;
                    parent[neighbour] = (byte) dir;
                    (step == 0 ? current : next).Add(neighbour);
                }
            }

            current.Clear();
            (current, next) = (next, current);
            level++;
            cancel.ThrowIfCancellationRequested();
        }

        // Every walkable tile still at a cost belongs to a region the clearings can't reach.
        var region = new List<int>();

        for (var start = 0; start < count; start++)
        {
            if (cost[start] == 0 ||
                cost[start] == ushort.MaxValue ||
                (_flags[start] & (TileFlags.Blocking | TileFlags.Visited)) != 0)
            {
                continue;
            }

            region.Clear();
            region.Add(start);
            _flags[start] |= TileFlags.Visited;
            var cheapest = start;

            for (var i = 0; i < region.Count; i++)
            {
                var index = region[i];

                if (cost[index] < cost[cheapest])
                    cheapest = index;

                var found = Neighbours(index, neighbours);

                for (var dir = 0; dir < found; dir++)
                {
                    var neighbour = neighbours[dir];

                    if (neighbour < 0 || (_flags[neighbour] & (TileFlags.Blocking | TileFlags.Visited)) != 0)
                        continue;

                    _flags[neighbour] |= TileFlags.Visited;
                    region.Add(neighbour);
                }
            }

            if (region.Count < _minRegionSize)
                continue;

            // Walk back to the clearings, clearing whatever blocks the way. Regions this one passes through are
            // reached too, and keep their own cost, so they may get a second path; that does no harm.
            var step = cheapest;

            while (cost[step] != 0)
            {
                if ((_flags[step] & TileFlags.Blocking) != 0)
                    Clear(step, reserve: false);

                step = Step(step, Opposite(parent[step]));
            }
        }

        for (var i = 0; i < count; i++)
        {
            _flags[i] &= ~TileFlags.Visited;
        }
    }

    private void MeasureBarrierDistance()
    {
        var count = _width * _height;
        _barrierDistance = new byte[count];
        Array.Fill(_barrierDistance, byte.MaxValue);

        var frontier = new List<int>();

        for (var i = 0; i < count; i++)
        {
            if ((_flags[i] & TileFlags.Barrier) == 0)
                continue;

            _barrierDistance[i] = 0;
            frontier.Add(i);
        }

        Span<int> neighbours = stackalloc int[4];

        for (var i = 0; i < frontier.Count; i++)
        {
            var index = frontier[i];
            var distance = _barrierDistance[index];

            if (distance == byte.MaxValue - 1)
                continue;

            var found = Neighbours(index, neighbours);

            for (var dir = 0; dir < found; dir++)
            {
                var neighbour = neighbours[dir];

                if (neighbour < 0 || _barrierDistance[neighbour] <= distance + 1)
                    continue;

                _barrierDistance[neighbour] = (byte) (distance + 1);
                frontier.Add(neighbour);
            }
        }
    }

    private Dictionary<Vector2i, List<KsPlanetPlacement>> PlaceMarkers()
    {
        var placements = new Dictionary<Vector2i, List<KsPlanetPlacement>>();
        var nextId = 0;
        var frontier = new List<int>();
        var seeds = new Dictionary<Vector2i, List<Vector2i>>();
        Span<int> neighbours = stackalloc int[8];

        foreach (var marker in _markers)
        {
            var random = new Random(_seed ^ (marker.Salt * 7919));
            var cellSize = Math.Max(1, (int) MathF.Ceiling(marker.Radius));
            seeds.Clear();

            for (var group = 0; group < marker.Groups; group++)
            {
                if (!TryFindSeed(marker, random, seeds, cellSize, out var seed))
                    continue;

                var size = random.Next(marker.MinGroup, marker.MaxGroup + 1);
                frontier.Clear();
                frontier.Add(seed);

                while (frontier.Count > 0 && size > 0)
                {
                    var pick = random.Next(frontier.Count);
                    var index = frontier[pick];
                    frontier.RemoveSwap(pick);

                    if (!IsCandidate(marker, index))
                        continue;

                    _flags[index] |= TileFlags.Occupied;
                    size--;

                    if (marker.Prototype is { } prototype)
                    {
                        var tile = new Vector2i(index % _width, index / _width) + _origin;
                        var chunk = SharedMapSystem.GetChunkIndices(tile, KsPlanetLayout.ChunkSize);

                        if (!placements.TryGetValue(chunk, out var list))
                        {
                            list = new List<KsPlanetPlacement>();
                            placements[chunk] = list;
                        }

                        list.Add(new KsPlanetPlacement(nextId++, tile, prototype));
                    }
                    else
                    {
                        _entities[index] = marker.Mask[_entities[index]];
                    }

                    var found = Neighbours8(index, neighbours);

                    for (var i = 0; i < found; i++)
                    {
                        var neighbour = neighbours[i];

                        if (neighbour >= 0 && !frontier.Contains(neighbour) && IsCandidate(marker, neighbour))
                            frontier.Add(neighbour);
                    }
                }
            }
        }

        return placements;
    }

    private bool TryFindSeed(Marker marker, Random random, Dictionary<Vector2i, List<Vector2i>> seeds, int cellSize, out int seed)
    {
        for (var attempt = 0; attempt < PlacementTries; attempt++)
        {
            var x = random.Next(_width);
            var y = random.Next(_height);
            var index = y * _width + x;

            if (!IsCandidate(marker, index) || TooClose(seeds, cellSize, marker.Radius, x, y))
                continue;

            var cell = new Vector2i(x / cellSize, y / cellSize);

            if (!seeds.TryGetValue(cell, out var list))
            {
                list = new List<Vector2i>();
                seeds[cell] = list;
            }

            list.Add(new Vector2i(x, y));
            seed = index;
            return true;
        }

        seed = -1;
        return false;
    }

    private bool TooClose(Dictionary<Vector2i, List<Vector2i>> seeds, int cellSize, float radius, int x, int y)
    {
        var cellsX = (_width + cellSize - 1) / cellSize;
        var cellsY = (_height + cellSize - 1) / cellSize;
        var cellX = x / cellSize;
        var cellY = y / cellSize;

        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var cx = cellX + dx;
                var cy = cellY + dy;

                if (_wrap)
                {
                    cx = KsPlanetWrap.Mod(cx, cellsX);
                    cy = KsPlanetWrap.Mod(cy, cellsY);
                }

                if (!seeds.TryGetValue(new Vector2i(cx, cy), out var list))
                    continue;

                foreach (var other in list)
                {
                    var ox = DeltaX(x, other.X);
                    var oy = DeltaY(y, other.Y);

                    if (ox * ox + oy * oy < radius * radius)
                        return true;
                }
            }
        }

        return false;
    }

    private bool IsCandidate(Marker marker, int index)
    {
        if ((_flags[index] & (TileFlags.Occupied | TileFlags.Reserved)) != 0)
            return false;

        if (marker.Prototype == null)
            return marker.Mask.ContainsKey(_entities[index]);

        if (_entities[index] != NoEntity ||
            (_flags[index] & (TileFlags.Blocking | TileFlags.Barrier)) != 0 ||
            _barrierDistance[index] < marker.MinBarrierDistance)
        {
            return false;
        }

        return StationDistance(index % _width, index / _width) >= marker.MinStationDistance;
    }

    #endregion

    #region Helpers

    private static bool Passes(float value, float threshold, bool invert)
    {
        return (invert ? -value : value) >= threshold;
    }

    private void SetTile(int index, byte tile)
    {
        _tiles[index] = tile;

        if (_barrierTiles.Contains(tile))
            _flags[index] |= TileFlags.Barrier;
        else
            _flags[index] &= ~TileFlags.Barrier;
    }

    /// <summary>
    ///     Takes whatever is on a tile off it, and leaves a river's core as its bank.
    /// </summary>
    private void Clear(int index, bool reserve)
    {
        _entities[index] = NoEntity;

        if ((_flags[index] & TileFlags.RiverCore) != 0 && _coreBank.TryGetValue(index, out var bank))
            _tiles[index] = bank;

        _flags[index] &= ~(TileFlags.Blocking | TileFlags.RiverCore | TileFlags.Barrier);

        if (_barrierTiles.Contains(_tiles[index]))
            _flags[index] |= TileFlags.Barrier;

        if (reserve)
            _flags[index] |= TileFlags.Reserved;
    }

    private bool AnyReserved(Box2i box)
    {
        for (var y = box.Bottom; y < box.Top; y++)
        {
            for (var x = box.Left; x < box.Right; x++)
            {
                if (TryIndex(x, y, out var index) && (_flags[index] & TileFlags.Reserved) != 0)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Tiles from the nearest grid footprint, measured across the seams if the planet wraps.
    /// </summary>
    private float StationDistance(int x, int y)
    {
        var best = float.MaxValue;

        foreach (var footprint in _footprints)
        {
            var dx = DistanceToSpan(x, footprint.Left, footprint.Right, _width);
            var dy = DistanceToSpan(y, footprint.Bottom, footprint.Top, _height);
            best = MathF.Min(best, MathF.Sqrt(dx * dx + dy * dy));
        }

        return best;
    }

    private int DistanceToSpan(int value, int min, int max, int size)
    {
        if (value >= min && value < max)
            return 0;

        var toMin = _wrap ? Math.Abs(KsPlanetWrap.Delta(value, min, size)) : Math.Abs(min - value);
        var toMax = _wrap ? Math.Abs(KsPlanetWrap.Delta(value, max - 1, size)) : Math.Abs(max - 1 - value);
        return Math.Min(toMin, toMax);
    }

    private int DeltaX(int a, int b) => _wrap ? KsPlanetWrap.Delta(a, b, _width) : b - a;

    private int DeltaY(int a, int b) => _wrap ? KsPlanetWrap.Delta(a, b, _height) : b - a;

    private bool TryIndex(int x, int y, out int index)
    {
        if (_wrap)
        {
            x = KsPlanetWrap.Mod(x, _width);
            y = KsPlanetWrap.Mod(y, _height);
        }
        else if (x < 0 || y < 0 || x >= _width || y >= _height)
        {
            index = -1;
            return false;
        }

        index = y * _width + x;
        return true;
    }

    private static readonly Vector2i[] Directions = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private static int Opposite(int dir) => dir ^ 1;

    /// <summary>
    ///     The neighbour one step in a direction, or -1 off the edge of a planet that doesn't wrap.
    /// </summary>
    private int Step(int index, int dir)
    {
        var offset = Directions[dir];
        return TryIndex(index % _width + offset.X, index / _width + offset.Y, out var next) ? next : -1;
    }

    /// <summary>
    ///     The four neighbours, by direction; -1 where there is none.
    /// </summary>
    private int Neighbours(int index, Span<int> neighbours)
    {
        for (var dir = 0; dir < 4; dir++)
        {
            neighbours[dir] = Step(index, dir);
        }

        return 4;
    }

    private int Neighbours8(int index, Span<int> neighbours)
    {
        var x = index % _width;
        var y = index / _width;
        var found = 0;

        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0)
                    continue;

                neighbours[found++] = TryIndex(x + dx, y + dy, out var next) ? next : -1;
            }
        }

        return found;
    }

    /// <summary>
    ///     A number from 0 up to 1 fixed by the seed, a salt and a tile, for thinning and picking without a shared RNG.
    /// </summary>
    private float Hash01(int salt, int x, int y)
    {
        unchecked
        {
            var hash = (uint) _seed * 0x9E3779B1u
                       ^ (uint) salt * 0x85EBCA77u
                       ^ (uint) x * 0xC2B2AE3Du
                       ^ (uint) y * 0x27D4EB2Fu;
            hash ^= hash >> 15;
            hash *= 0x2C1B3C6Du;
            hash ^= hash >> 12;
            hash *= 0x297A2D39u;
            hash ^= hash >> 15;
            return (hash >> 8) * (1f / 16777216f);
        }
    }

    #endregion
}
