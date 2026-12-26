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
///     Lays a planet out one region at a time. Everything the prototype refers to is resolved in the constructor, on the
///         main thread, and only read afterwards, so any number of regions can be generated at once on workers.
/// </summary>
/// <remarks>
///     <para>A region comes out the same whichever regions were made before it, or whether they were made at all:
///         <list type="bullet">
///             <item>Tiles, rivers, rock and the clearings around grids and ruins are decided tile by tile.</item>
///             <item>Distances to barriers are measured over the region plus an apron around it, as wide as anything
///                 keeps its distance. Barriers in the apron are taken before any path was cut through them, which can
///                 only make a tile seem nearer a barrier than it is: a little less flora by a path, never too much.</item>
///             <item>Connectivity meets at gates: fixed spots on every edge between two regions, cleared by both. Each
///                 region joins all its open ground to its gates, so the whole planet is joined up.</item>
///             <item>Markers are drawn per cell, one group at most, cells never crossing a region's edge.</item>
///             <item>Ruins are placed for the whole planet in the constructor, without any terrain.</item>
///         </list></para>
///     <para>Indices wrap when the planet does, so the apron reaches across the seams.</para>
/// </remarks>
public sealed class KsPlanetRegionGenerator
{
    [Flags]
    private enum TileFlags : byte
    {
        None = 0,

        /// <summary>
        ///     Can't be walked through, or shouldn't be: rock, lava. Connectivity cuts paths through it.
        /// </summary>
        Blocking = 1 << 0,

        /// <summary>
        ///     Flora and mobs keep their distance from it.
        /// </summary>
        Barrier = 1 << 1,

        /// <summary>
        ///     Kept clear for a grid, a ruin or a gate.
        /// </summary>
        Reserved = 1 << 2,

        /// <summary>
        ///     Holds a liquid entity (a river's core). A path cut through it leaves the tile that was under it.
        /// </summary>
        Liquid = 1 << 3,

        /// <summary>
        ///     A marker already went here.
        /// </summary>
        Occupied = 1 << 4,

        Visited = 1 << 5,

        /// <summary>
        ///     Past the edge of a planet that doesn't wrap: nothing at all.
        /// </summary>
        Outside = 1 << 6,
    }

    private sealed record TileLayer(KsPlanetNoise Noise, float Threshold, bool Invert, byte Tile, HashSet<byte> Allowed);

    /// <param name="Allowed">Tiles the river may run over; empty means any.</param>
    /// <param name="ClearTiles">Tiles turned back to the base tile within <paramref name="ClearRadius"/> of the core.</param>
    private sealed record River(
        KsPlanetNoise Noise,
        float CoreThreshold,
        float BankThreshold,
        byte? BankTile,
        byte? CoreTile,
        byte CoreEntity,
        bool Walkable,
        KsPlanetNoise? Crossing,
        float CrossingThreshold,
        HashSet<byte> Allowed,
        HashSet<byte> ClearTiles,
        int ClearRadius)
    {
        /// <summary>
        ///     Whether the river proper breaks here, leaving bank to walk across.
        /// </summary>
        public bool IsCrossing(int px, int py) => Crossing != null && Crossing.Sample(px, py) >= CrossingThreshold;
    }

    private sealed record EntityLayer(
        int Salt,
        KsPlanetNoise Noise,
        float Threshold,
        bool Invert,
        float Density,
        float EdgeFalloff,
        bool Barrier,
        bool Walkable,
        int MinBarrierDistance,
        int BarrierFalloff,
        byte[] Entities,
        HashSet<byte> Allowed);

    private sealed record Marker(
        int Salt,
        Dictionary<byte, byte> Mask,
        EntProtoId? Prototype,
        int CellSize,
        float Chance,
        int MinGroup,
        int MaxGroup,
        int MinBarrierDistance,
        int MinStationDistance);

    private sealed record Ruin(ProtoId<KsPlanetRuinPrototype> Id, Vector2i Footprint, int MinDistance, int MaxDistance);

    public const int RegionSize = KsPlanetRegion.Size;

    private const byte NoEntity = 0;
    private const int RuinMargin = 4;
    private const int RuinCellSize = 512;
    private const int PlacementTries = 40;

    /// <summary>
    ///     How far from a region's corner its gates may be, so a gate is never at a corner, where three regions meet.
    /// </summary>
    private const int GateInset = 8;

    private readonly int _width;
    private readonly int _height;
    private readonly bool _wrap;
    private readonly int _seed;
    private readonly Vector2i _origin;
    private readonly int _apron;

    private readonly byte _baseTile;
    private readonly List<TileLayer> _tileLayers = new();
    private readonly List<River> _rivers = new();
    private readonly List<EntityLayer> _entityLayers = new();
    private readonly HashSet<byte> _barrierTiles = new();
    private readonly bool _ensureConnectivity;
    private readonly int _minRegionSize;
    private readonly List<Marker> _markers = new();
    private readonly int _stationClearance;

    /// <summary>
    ///     Grids on the map when the planet was made, in array coordinates (they may run past the planet on a small one).
    /// </summary>
    private readonly List<Box2i> _footprints = new();

    /// <summary>
    ///     Ruins, in array coordinates.
    /// </summary>
    private readonly List<Box2i> _ruinBoxes = new();

    private readonly List<int> _tilePalette = new();
    private readonly Dictionary<int, byte> _tileLookup = new();
    private readonly List<EntProtoId?> _entityPalette = new() { null };
    private readonly Dictionary<EntProtoId, byte> _entityLookup = new();

    /// <summary>
    ///     The planet's shape, palettes and ruins, without any regions yet.
    /// </summary>
    public readonly KsPlanetTerrain Terrain;

    public KsPlanetRegionGenerator(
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

        // First, so that it is KsPlanetTerrain.BaseTileIndex.
        _baseTile = Tile(proto.BaseTile);

        foreach (var layer in proto.Tiles)
        {
            _tileLayers.Add(new TileLayer(Noise(layer.Noise), layer.Threshold, layer.Invert, Tile(layer.Tile), Tiles(layer.AllowedTiles)));
        }

        // Every distance anything keeps, so the apron is wide enough for all of them to be measured exactly.
        var reach = 1;

        foreach (var river in proto.Rivers)
        {
            _rivers.Add(new River(Noise(river.Noise),
                river.CoreThreshold,
                river.BankThreshold,
                river.BankTile is { } bank ? Tile(bank) : null,
                river.CoreTile is { } core ? Tile(core) : null,
                river.CoreEntity is { } coreEntity ? Entity(coreEntity) : NoEntity,
                river.Walkable,
                river.CrossingNoise is { } crossing ? Noise(crossing) : null,
                river.CrossingThreshold,
                Tiles(river.AllowedTiles),
                Tiles(river.ClearTiles),
                river.ClearRadius));

            reach = Math.Max(reach, river.ClearRadius);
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
                layer.Walkable,
                layer.MinBarrierDistance,
                layer.BarrierFalloff,
                layer.Entities.Select(Entity).ToArray(),
                Tiles(layer.AllowedTiles)));

            reach = Math.Max(reach, layer.MinBarrierDistance + layer.BarrierFalloff);
        }

        foreach (var tile in proto.BarrierTiles)
        {
            _barrierTiles.Add(Tile(tile));
        }

        _ensureConnectivity = proto.EnsureConnectivity;
        _minRegionSize = proto.MinRegionSize;
        _stationClearance = proto.StationClearance;

        foreach (var marker in proto.Markers)
        {
            var layer = prototypes.Index(marker.Layer);
            var mask = new Dictionary<byte, byte>();

            foreach (var (from, to) in layer.EntityMask)
            {
                mask[Entity(from)] = Entity(to);
            }

            // The same density as the biome's marker layers, per Size x Size area one group per Radius x Radius, capped;
            //      dealt out as a chance per cell. Cells are the largest power of two up to the radius, so that they
            //      tile a region exactly.
            var radius = Math.Max(1f, layer.Radius);
            var perArea = Math.Min(layer.MaxCount, (int) ((layer.Size - radius) * (layer.Size - radius) / (radius * radius)));
            var cell = 1;

            while (cell * 2 <= radius && cell * 2 <= RegionSize)
            {
                cell *= 2;
            }

            var chance = Math.Min(1f, perArea * (float) (cell * cell) / (layer.Size * layer.Size));

            _markers.Add(new Marker(++salt,
                mask,
                layer.Prototype is { } prototype ? new EntProtoId(prototype) : (EntProtoId?) null,
                cell,
                chance,
                layer.MinGroupSize,
                layer.MaxGroupSize,
                marker.MinBarrierDistance,
                marker.MinStationDistance ?? proto.MobStationClearance));

            reach = Math.Max(reach, marker.MinBarrierDistance);
        }

        _apron = reach + 1;

        foreach (var footprint in footprints)
        {
            _footprints.Add(footprint.Translated(-_origin));
        }

        var ruins = PlaceRuins(proto, prototypes);
        Terrain = new KsPlanetTerrain(_width, _height, _wrap, _tilePalette.ToArray(), _entityPalette.ToArray(), ruins);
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

    /// <summary>
    ///     Builds one region. Safe to call from any thread, for any number of regions at once.
    /// </summary>
    public KsPlanetRegion Generate(Vector2i region, CancellationToken cancel = default)
    {
        var work = new Work(this, region);

        work.LayTiles();
        cancel.ThrowIfCancellationRequested();
        work.LayRivers();
        cancel.ThrowIfCancellationRequested();
        work.LayEntities(barrier: true);
        work.ClearReserved();
        cancel.ThrowIfCancellationRequested();

        if (_ensureConnectivity)
            work.Connect();

        cancel.ThrowIfCancellationRequested();
        work.MeasureBarrierDistance();
        work.LayEntities(barrier: false);
        cancel.ThrowIfCancellationRequested();
        return work.Finish();
    }

    /// <summary>
    ///     Builds every region and assembles the whole planet. For tests and tools; the game builds regions as they are
    ///         wanted.
    /// </summary>
    public KsPlanetLayout GenerateAll()
    {
        var regions = new List<KsPlanetRegion>();

        for (var y = 0; y < Terrain.RegionsY; y++)
        {
            for (var x = 0; x < Terrain.RegionsX; x++)
            {
                regions.Add(Generate(new Vector2i(x, y)));
            }
        }

        return new KsPlanetLayout(Terrain, regions);
    }

    #region Planet-wide

    private List<KsPlanetRuinPlacement> PlaceRuins(KsPlanetPrototype proto, IPrototypeManager prototypes)
    {
        var placed = new List<KsPlanetRuinPlacement>();
        var ruins = proto.Ruins.Select(r =>
        {
            var ruin = prototypes.Index(r.Key);
            return (Ruin: new Ruin(r.Key, ruin.Footprint, ruin.MinStationDistance, ruin.MaxStationDistance), Weight: r.Value);
        }).ToList();

        var maxRuins = Math.Max(proto.MinRuins, proto.MaxRuins);

        if (ruins.Count == 0 || maxRuins <= 0)
            return placed;

        // At most one ruin per cell, so ruins spread out and never overlap.
        var random = new Random(_seed ^ 0x5EED21);
        var cellsX = Math.Max(1, _width / RuinCellSize);
        var cellsY = Math.Max(1, _height / RuinCellSize);
        var cells = Enumerable.Range(0, cellsX * cellsY).OrderBy(_ => random.Next()).ToList();
        var count = random.Next(proto.MinRuins, maxRuins + 1);
        var totalWeight = ruins.Sum(r => r.Weight);
        var cellWidth = _width / cellsX;
        var cellHeight = _height / cellsY;

        foreach (var cell in cells)
        {
            if (placed.Count >= count)
                break;

            var pick = random.NextSingle() * totalWeight;
            var ruin = ruins[^1].Ruin;

            foreach (var (candidate, weight) in ruins)
            {
                pick -= weight;

                if (pick > 0f)
                    continue;

                ruin = candidate;
                break;
            }

            var halfX = ruin.Footprint.X / 2 + RuinMargin;
            var halfY = ruin.Footprint.Y / 2 + RuinMargin;

            if (halfX * 2 >= cellWidth || halfY * 2 >= cellHeight)
                continue;

            var cellOrigin = new Vector2i(cell % cellsX * cellWidth, cell / cellsX * cellHeight);

            for (var attempt = 0; attempt < PlacementTries; attempt++)
            {
                var centre = cellOrigin + new Vector2i(
                    random.Next(halfX, cellWidth - halfX),
                    random.Next(halfY, cellHeight - halfY));
                var distance = StationDistance(centre.X, centre.Y);

                if (distance < ruin.MinDistance || distance > ruin.MaxDistance)
                    continue;

                var box = Box2i.FromDimensions(centre - ruin.Footprint / 2, ruin.Footprint);
                _ruinBoxes.Add(box);
                placed.Add(new KsPlanetRuinPlacement(placed.Count, ruin.Id, box.Translated(_origin), centre + _origin, random.Next()));
                break;
            }
        }

        return placed;
    }

    /// <summary>
    ///     Where the gate on an edge between two regions is, along that edge: from a hash of the edge, inset from its
    ///         ends.
    /// </summary>
    /// <param name="vertical">An edge running north to south, between a region and the one east of it.</param>
    /// <param name="line">The column of regions east of a vertical edge, or the row north of a horizontal one.</param>
    /// <param name="along">The row of regions a vertical edge belongs to, or the column for a horizontal one.</param>
    private int GateOffset(bool vertical, int line, int along)
    {
        var span = RegionSize - GateInset * 2 - 1;
        return GateInset + (int) (Hash01(vertical ? 7001 : 7002, line, along) * span);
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

    /// <summary>
    ///     Whether an array-coordinate tile lies in a box, across the seams if the planet wraps.
    /// </summary>
    private bool InBox(int x, int y, Box2i box)
    {
        if (!_wrap)
            return x >= box.Left && x < box.Right && y >= box.Bottom && y < box.Top;

        return KsPlanetWrap.Mod(x - box.Left, _width) < box.Width && KsPlanetWrap.Mod(y - box.Bottom, _height) < box.Height;
    }

    /// <summary>
    ///     A number from 0 up to 1 fixed by the seed, a salt and two coordinates, for thinning and picking without a
    ///         shared random number generator.
    /// </summary>
    private float Hash01(int salt, int x, int y)
    {
        return (Hash(_seed, salt, x, y) >> 8) * (1f / 16777216f);
    }

    /// <summary>
    ///     A hash of a seed, a salt and two coordinates that is the same in every run, unlike
    ///         <see cref="HashCode.Combine{T1,T2}"/>, so whatever it picks comes back the same after a restart.
    /// </summary>
    public static uint Hash(int seed, int salt, int x, int y)
    {
        unchecked
        {
            var hash = (uint) seed * 0x9E3779B1u
                       ^ (uint) salt * 0x85EBCA77u
                       ^ (uint) x * 0xC2B2AE3Du
                       ^ (uint) y * 0x27D4EB2Fu;
            hash ^= hash >> 15;
            hash *= 0x2C1B3C6Du;
            hash ^= hash >> 12;
            hash *= 0x297A2D39u;
            hash ^= hash >> 15;
            return hash;
        }
    }

    #endregion

    /// <summary>
    ///     One region being built: the region and its apron, in scratch arrays of their own.
    /// </summary>
    private sealed class Work
    {
        private static readonly Vector2i[] Directions = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

        private readonly KsPlanetRegionGenerator _gen;
        private readonly Vector2i _region;

        /// <summary>
        ///     Side of the scratch area: the region and the apron on both sides.
        /// </summary>
        private readonly int _side;

        /// <summary>
        ///     Array coordinates of the scratch area's corner, before wrapping.
        /// </summary>
        private readonly int _left;

        private readonly int _bottom;

        private readonly byte[] _tiles;
        private readonly byte[] _entities;
        private readonly TileFlags[] _flags;
        private readonly byte[] _barrierDistance;

        /// <summary>
        ///     The tile under each <see cref="TileFlags.Liquid"/> tile, which a path cut through the liquid leaves.
        /// </summary>
        private readonly Dictionary<int, byte> _underLiquid = new();

        private readonly Dictionary<Vector2i, List<KsPlanetPlacement>> _placements = new();

        public Work(KsPlanetRegionGenerator gen, Vector2i region)
        {
            _gen = gen;
            _region = region;
            _side = RegionSize + gen._apron * 2;
            _left = region.X * RegionSize - gen._apron;
            _bottom = region.Y * RegionSize - gen._apron;

            var count = _side * _side;
            _tiles = new byte[count];
            _entities = new byte[count];
            _flags = new TileFlags[count];
            _barrierDistance = new byte[count];

            if (gen._wrap)
                return;

            for (var y = 0; y < _side; y++)
            {
                for (var x = 0; x < _side; x++)
                {
                    var (px, py) = Planet(x, y);

                    if (px < 0 || py < 0 || px >= gen._width || py >= gen._height)
                        _flags[y * _side + x] = TileFlags.Outside;
                }
            }
        }

        #region Passes

        public void LayTiles()
        {
            ForEachInside(0, _side, (index, px, py) =>
            {
                var tile = _gen._baseTile;

                foreach (var layer in _gen._tileLayers)
                {
                    if (layer.Allowed.Count > 0 && !layer.Allowed.Contains(tile))
                        continue;

                    var value = layer.Noise.Sample(px, py);

                    if ((layer.Invert ? -value : value) >= layer.Threshold)
                        tile = layer.Tile;
                }

                SetTile(index, tile);
            });
        }

        public void LayRivers()
        {
            var cores = new List<int>();

            foreach (var river in _gen._rivers)
            {
                cores.Clear();

                ForEachInside(0, _side, (index, px, py) =>
                {
                    if (river.Allowed.Count > 0 && !river.Allowed.Contains(_tiles[index]))
                        return;

                    var value = river.Noise.Sample(px, py);
                    var onBank = value >= river.BankThreshold;
                    var onCore = value >= river.CoreThreshold && !river.IsCrossing(px, py);

                    if (!onBank && !onCore)
                        return;

                    var bank = river.BankTile ?? _tiles[index];

                    if (onBank)
                        SetTile(index, bank);

                    if (!onCore)
                        return;

                    Flood(index, river.CoreTile, river.CoreEntity, bank, blocking: !river.Walkable);

                    if (river.CoreEntity != NoEntity)
                        cores.Add(index);
                });

                if (river.ClearRadius > 0 && river.ClearTiles.Count > 0)
                    ClearAroundRiver(river, cores);
            }
        }

        /// <summary>
        ///     Turns the river's clear tiles back to the base tile within its clear radius of its core, the tile under the
        ///         core included, so that a crossing cut through it later isn't one of them either.
        /// </summary>
        private void ClearAroundRiver(River river, List<int> cores)
        {
            // Walking steps from the nearest core, for every tile reached so far.
            var steps = new Dictionary<int, int>();
            var frontier = new List<int>();

            foreach (var core in cores)
            {
                steps[core] = 0;
                frontier.Add(core);
            }

            Span<int> neighbours = stackalloc int[4];

            for (var i = 0; i < frontier.Count; i++)
            {
                var index = frontier[i];

                if (river.ClearTiles.Contains(_tiles[index]))
                    SetTile(index, _gen._baseTile);

                if (_underLiquid.TryGetValue(index, out var under) && river.ClearTiles.Contains(under))
                    _underLiquid[index] = _gen._baseTile;

                if (steps[index] == river.ClearRadius)
                    continue;

                Neighbours(index, neighbours, 0, _side);

                foreach (var neighbour in neighbours)
                {
                    if (neighbour < 0 || steps.ContainsKey(neighbour))
                        continue;

                    steps[neighbour] = steps[index] + 1;
                    frontier.Add(neighbour);
                }
            }
        }

        /// <summary>
        ///     Entities from the layers that are barriers (rock) over the whole scratch area, or the rest (flora) over the
        ///         region alone, since those depend on the distance to barriers.
        /// </summary>
        public void LayEntities(bool barrier)
        {
            var from = barrier ? 0 : _gen._apron;
            var to = barrier ? _side : _gen._apron + RegionSize;

            foreach (var layer in _gen._entityLayers)
            {
                if (layer.Barrier != barrier)
                    continue;

                ForEachInside(from, to, (index, px, py) =>
                {
                    if (_entities[index] != NoEntity ||
                        (_flags[index] & TileFlags.Reserved) != 0 ||
                        layer.Allowed.Count > 0 && !layer.Allowed.Contains(_tiles[index]))
                    {
                        return;
                    }

                    var value = layer.Noise.Sample(px, py);

                    if (layer.Invert)
                        value = -value;

                    if (value < layer.Threshold)
                        return;

                    var chance = layer.Density;

                    if (layer.EdgeFalloff > 0f)
                        chance *= Math.Clamp((value - layer.Threshold) / layer.EdgeFalloff, 0f, 1f);

                    if (layer.MinBarrierDistance > 0 || layer.BarrierFalloff > 0)
                    {
                        var distance = _barrierDistance[index] - layer.MinBarrierDistance;

                        if (distance < 0)
                            return;

                        if (layer.BarrierFalloff > 0)
                            chance *= Math.Min(1f, (distance + 1f) / (layer.BarrierFalloff + 1f));
                    }

                    if (chance < 1f && _gen.Hash01(layer.Salt, px, py) >= chance)
                        return;

                    _entities[index] = layer.Entities.Length == 1
                        ? layer.Entities[0]
                        : layer.Entities[(int) (_gen.Hash01(layer.Salt + 1000, px, py) * layer.Entities.Length)];

                    if (barrier)
                        _flags[index] |= layer.Walkable ? TileFlags.Barrier : TileFlags.Blocking | TileFlags.Barrier;
                });
            }
        }

        /// <summary>
        ///     Clears and keeps clear the ground around every grid, every ruin's footprint, and the gates of this region
        ///         and its neighbours.
        /// </summary>
        public void ClearReserved()
        {
            ForEachInside(0, _side, (index, px, py) =>
            {
                var reserve = false;

                foreach (var footprint in _gen._footprints)
                {
                    reserve |= _gen.InBox(px, py, footprint.Enlarged(_gen._stationClearance));
                }

                foreach (var ruin in _gen._ruinBoxes)
                {
                    reserve |= _gen.InBox(px, py, ruin);
                }

                if (reserve)
                    Clear(index, reserve: true);
            });

            if (!_gen._ensureConnectivity)
                return;

            // The gates on every edge of this region and of those around it that the apron reaches.
            for (var ry = _region.Y - 1; ry <= _region.Y + 1; ry++)
            {
                for (var rx = _region.X - 1; rx <= _region.X + 1; rx++)
                {
                    foreach (var gate in GatesOf(rx, ry))
                    {
                        ForEachLocal(gate.X, gate.Y, index => Clear(index, reserve: true));
                    }
                }
            }
        }

        /// <summary>
        ///     The gate tiles on the four edges of a region, two tiles wide on each side of each edge, in array
        ///         coordinates. None on an edge that is the edge of a planet that doesn't wrap.
        /// </summary>
        private IEnumerable<Vector2i> GatesOf(int rx, int ry)
        {
            var regionsX = _gen._width / RegionSize;
            var regionsY = _gen._height / RegionSize;

            if (!_gen._wrap && (rx < 0 || ry < 0 || rx >= regionsX || ry >= regionsY))
                yield break;

            var wrappedX = KsPlanetWrap.Mod(rx, regionsX);
            var wrappedY = KsPlanetWrap.Mod(ry, regionsY);

            // West and east edges: vertical, at the region's first column and one past its last.
            foreach (var column in new[] { wrappedX, wrappedX + 1 })
            {
                if (!_gen._wrap && (column == 0 || column == regionsX))
                    continue;

                var x = column * RegionSize;
                var y = wrappedY * RegionSize + _gen.GateOffset(true, KsPlanetWrap.Mod(column, regionsX), wrappedY);

                for (var dy = 0; dy < 2; dy++)
                {
                    yield return new Vector2i(x - 1, y + dy);
                    yield return new Vector2i(x, y + dy);
                }
            }

            foreach (var row in new[] { wrappedY, wrappedY + 1 })
            {
                if (!_gen._wrap && (row == 0 || row == regionsY))
                    continue;

                var y = row * RegionSize;
                var x = wrappedX * RegionSize + _gen.GateOffset(false, KsPlanetWrap.Mod(row, regionsY), wrappedX);

                for (var dx = 0; dx < 2; dx++)
                {
                    yield return new Vector2i(x + dx, y - 1);
                    yield return new Vector2i(x + dx, y);
                }
            }
        }

        /// <summary>
        ///     Joins every open area of the region to one root, by clearing the path through the fewest blocking tiles:
        ///         every area big enough, every area holding a gate or a clearing, and every area running on past the
        ///         region's edge. All of a region's gates are then joined, and so are all the regions. Only the region's
        ///         own tiles are searched and cut.
        /// </summary>
        public void Connect()
        {
            var from = _gen._apron;
            var to = _gen._apron + RegionSize;
            var count = _side * _side;
            var cost = new ushort[count];
            var parent = new byte[count];
            Array.Fill(cost, ushort.MaxValue);

            var current = new List<int>();
            var next = new List<int>();

            // The root: the first gate or clearing. One root, not all of them, or the region could end up as several
            //      groups each joined to its own.
            for (var y = from; y < to && current.Count == 0; y++)
            {
                for (var x = from; x < to; x++)
                {
                    var index = y * _side + x;

                    if ((_flags[index] & (TileFlags.Reserved | TileFlags.Blocking | TileFlags.Outside)) != TileFlags.Reserved)
                        continue;

                    cost[index] = 0;
                    current.Add(index);
                    break;
                }
            }

            // A region with neither, on a planet of one region that doesn't wrap, is joined from its middle.
            if (current.Count == 0)
            {
                var middle = (from + RegionSize / 2) * _side + from + RegionSize / 2;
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

                    Neighbours(index, neighbours, from, to);

                    for (var dir = 0; dir < 4; dir++)
                    {
                        var neighbour = neighbours[dir];

                        if (neighbour < 0 || (_flags[neighbour] & TileFlags.Outside) != 0)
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
            }

            // Every open tile still at a cost belongs to an area the gates can't reach.
            var area = new List<int>();

            for (var y = from; y < to; y++)
            {
                for (var x = from; x < to; x++)
                {
                    var start = y * _side + x;

                    if (cost[start] == 0 ||
                        cost[start] == ushort.MaxValue ||
                        (_flags[start] & (TileFlags.Blocking | TileFlags.Visited | TileFlags.Outside)) != 0)
                    {
                        continue;
                    }

                    area.Clear();
                    area.Add(start);
                    _flags[start] |= TileFlags.Visited;
                    var cheapest = start;
                    var mustJoin = false;

                    for (var i = 0; i < area.Count; i++)
                    {
                        var index = area[i];

                        if (cost[index] < cost[cheapest])
                            cheapest = index;

                        // An area running on past the region's edge may be big enough with the rest of it, which
                        //      this region can't see; one holding a gate or a clearing must be joined whatever its size.
                        var x2 = index % _side;
                        var y2 = index / _side;
                        mustJoin |= x2 == from || y2 == from || x2 == to - 1 || y2 == to - 1 ||
                                    (_flags[index] & TileFlags.Reserved) != 0;

                        Neighbours(index, neighbours, from, to);

                        foreach (var neighbour in neighbours)
                        {
                            if (neighbour < 0 ||
                                (_flags[neighbour] & (TileFlags.Blocking | TileFlags.Visited | TileFlags.Outside)) != 0)
                            {
                                continue;
                            }

                            _flags[neighbour] |= TileFlags.Visited;
                            area.Add(neighbour);
                        }
                    }

                    if (area.Count < _gen._minRegionSize && !mustJoin)
                        continue;

                    // Walk back to the root, clearing whatever blocks the way.
                    var walk = cheapest;

                    while (cost[walk] != 0)
                    {
                        if ((_flags[walk] & TileFlags.Blocking) != 0)
                            Clear(walk, reserve: false);

                        walk = Step(walk, parent[walk] ^ 1, from, to);
                    }
                }
            }

            for (var i = 0; i < count; i++)
            {
                _flags[i] &= ~TileFlags.Visited;
            }
        }

        public void MeasureBarrierDistance()
        {
            Array.Fill(_barrierDistance, byte.MaxValue);
            var frontier = new List<int>();

            for (var i = 0; i < _flags.Length; i++)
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

                if (distance >= _gen._apron)
                    continue;

                Neighbours(index, neighbours, 0, _side);

                foreach (var neighbour in neighbours)
                {
                    if (neighbour < 0 || _barrierDistance[neighbour] <= distance + 1)
                        continue;

                    _barrierDistance[neighbour] = (byte) (distance + 1);
                    frontier.Add(neighbour);
                }
            }
        }

        /// <summary>
        ///     Markers, cell by cell over the region: a hash of the cell decides whether it has a group and where its
        ///         search starts; the group grows from there, inside the cell.
        /// </summary>
        private void PlaceMarkers()
        {
            var frontier = new List<int>();

            foreach (var marker in _gen._markers)
            {
                var cells = RegionSize / marker.CellSize;

                for (var cy = 0; cy < cells; cy++)
                {
                    for (var cx = 0; cx < cells; cx++)
                    {
                        // The cell in array coordinates, which is what its hash is taken from.
                        var cellX = _region.X * cells + cx;
                        var cellY = _region.Y * cells + cy;

                        if (_gen.Hash01(marker.Salt, cellX, cellY) >= marker.Chance)
                            continue;

                        var random = new Random((int) (_gen.Hash01(marker.Salt + 5000, cellX, cellY) * int.MaxValue));
                        var cellLeft = _gen._apron + cx * marker.CellSize;
                        var cellBottom = _gen._apron + cy * marker.CellSize;
                        var cellRight = cellLeft + marker.CellSize;
                        var cellTop = cellBottom + marker.CellSize;
                        var seed = -1;

                        for (var attempt = 0; attempt < PlacementTries; attempt++)
                        {
                            var index = (cellBottom + random.Next(marker.CellSize)) * _side + cellLeft + random.Next(marker.CellSize);

                            if (!IsCandidate(marker, index))
                                continue;

                            seed = index;
                            break;
                        }

                        if (seed < 0)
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
                                AddPlacement(index, prototype);
                            else
                                _entities[index] = marker.Mask[_entities[index]];

                            for (var dy = -1; dy <= 1; dy++)
                            {
                                for (var dx = -1; dx <= 1; dx++)
                                {
                                    var x = index % _side + dx;
                                    var y = index / _side + dy;

                                    if ((dx == 0 && dy == 0) || x < cellLeft || x >= cellRight || y < cellBottom || y >= cellTop)
                                        continue;

                                    var neighbour = y * _side + x;

                                    if (!frontier.Contains(neighbour) && IsCandidate(marker, neighbour))
                                        frontier.Add(neighbour);
                                }
                            }
                        }
                    }
                }
            }
        }

        private bool IsCandidate(Marker marker, int index)
        {
            if ((_flags[index] & (TileFlags.Occupied | TileFlags.Reserved | TileFlags.Outside)) != 0)
                return false;

            if (marker.Prototype == null)
                return marker.Mask.ContainsKey(_entities[index]);

            if (_entities[index] != NoEntity ||
                (_flags[index] & (TileFlags.Blocking | TileFlags.Barrier)) != 0 ||
                _barrierDistance[index] < marker.MinBarrierDistance)
            {
                return false;
            }

            var (px, py) = Wrapped(index);
            return _gen.StationDistance(px, py) >= marker.MinStationDistance;
        }

        private void AddPlacement(int index, EntProtoId prototype)
        {
            var (px, py) = Wrapped(index);
            var tile = new Vector2i(px, py) + _gen._origin;
            var chunk = SharedMapSystem.GetChunkIndices(tile, KsPlanetTerrain.ChunkSize);

            if (!_placements.TryGetValue(chunk, out var list))
            {
                list = new List<KsPlanetPlacement>();
                _placements[chunk] = list;
            }

            list.Add(new KsPlanetPlacement(py * _gen._width + px, tile, prototype));
        }

        /// <summary>
        ///     Places the markers and copies the region out of the scratch area.
        /// </summary>
        public KsPlanetRegion Finish()
        {
            PlaceMarkers();

            var tiles = new byte[RegionSize * RegionSize];
            var entities = new byte[RegionSize * RegionSize];

            for (var y = 0; y < RegionSize; y++)
            {
                var from = (y + _gen._apron) * _side + _gen._apron;
                Array.Copy(_tiles, from, tiles, y * RegionSize, RegionSize);
                Array.Copy(_entities, from, entities, y * RegionSize, RegionSize);
            }

            return new KsPlanetRegion(_region, tiles, entities, _placements);
        }

        #endregion

        #region Helpers

        /// <summary>
        ///     Array coordinates of a scratch tile, before wrapping.
        /// </summary>
        private (int X, int Y) Planet(int x, int y) => (_left + x, _bottom + y);

        /// <summary>
        ///     Array coordinates of a scratch tile, wrapped onto the planet.
        /// </summary>
        private (int X, int Y) Wrapped(int index)
        {
            var (x, y) = Planet(index % _side, index / _side);

            if (!_gen._wrap)
                return (x, y);

            return (KsPlanetWrap.Mod(x, _gen._width), KsPlanetWrap.Mod(y, _gen._height));
        }

        /// <summary>
        ///     Runs over the square of scratch tiles from <paramref name="from"/> to <paramref name="to"/> on both axes
        ///         that lie on the planet, with their wrapped array coordinates.
        /// </summary>
        private void ForEachInside(int from, int to, Action<int, int, int> action)
        {
            for (var y = from; y < to; y++)
            {
                for (var x = from; x < to; x++)
                {
                    var index = y * _side + x;

                    if ((_flags[index] & TileFlags.Outside) != 0)
                        continue;

                    var (px, py) = Wrapped(index);
                    action(index, px, py);
                }
            }
        }

        /// <summary>
        ///     Every scratch tile standing for an array-coordinate tile: one, or more where a small wrapping planet is
        ///         narrower than the scratch area.
        /// </summary>
        private void ForEachLocal(int px, int py, Action<int> action)
        {
            var stepX = _gen._wrap ? _gen._width : int.MaxValue;
            var stepY = _gen._wrap ? _gen._height : int.MaxValue;
            var startX = _gen._wrap ? _left + KsPlanetWrap.Mod(px - _left, _gen._width) : px;
            var startY = _gen._wrap ? _bottom + KsPlanetWrap.Mod(py - _bottom, _gen._height) : py;

            for (var y = startY - _bottom; y >= 0 && y < _side; y = stepY == int.MaxValue ? _side : y + stepY)
            {
                for (var x = startX - _left; x >= 0 && x < _side; x = stepX == int.MaxValue ? _side : x + stepX)
                {
                    var index = y * _side + x;

                    if ((_flags[index] & TileFlags.Outside) == 0)
                        action(index);
                }
            }
        }

        private void SetTile(int index, byte tile)
        {
            _tiles[index] = tile;

            if (_gen._barrierTiles.Contains(tile))
                _flags[index] |= TileFlags.Barrier;
            else if ((_flags[index] & TileFlags.Liquid) == 0) // the liquid is a barrier whatever is under it
                _flags[index] &= ~TileFlags.Barrier;
        }

        /// <summary>
        ///     Puts a liquid entity on a tile, over <paramref name="tile"/> if one is given. Flora and mobs keep back from
        ///         it; if it is <paramref name="blocking"/> a path may be cut through it, which leaves <paramref name="under"/>.
        /// </summary>
        private void Flood(int index, byte? tile, byte entity, byte under, bool blocking)
        {
            if (tile is { } liquidTile)
                SetTile(index, liquidTile);

            if (entity == NoEntity)
                return;

            _entities[index] = entity;
            _flags[index] |= TileFlags.Barrier | TileFlags.Liquid;
            _underLiquid[index] = under;

            if (blocking)
                _flags[index] |= TileFlags.Blocking;
        }

        /// <summary>
        ///     Takes whatever is on a tile off it, and leaves a liquid as the tile under it.
        /// </summary>
        private void Clear(int index, bool reserve)
        {
            _entities[index] = NoEntity;

            if ((_flags[index] & TileFlags.Liquid) != 0 && _underLiquid.TryGetValue(index, out var under))
                _tiles[index] = under;

            _flags[index] &= ~(TileFlags.Blocking | TileFlags.Liquid | TileFlags.Barrier);

            if (_gen._barrierTiles.Contains(_tiles[index]))
                _flags[index] |= TileFlags.Barrier;

            if (reserve)
                _flags[index] |= TileFlags.Reserved;
        }

        /// <summary>
        ///     The neighbour one step in a direction, inside the square from <paramref name="from"/> to
        ///         <paramref name="to"/>, or -1.
        /// </summary>
        private int Step(int index, int dir, int from, int to)
        {
            var x = index % _side + Directions[dir].X;
            var y = index / _side + Directions[dir].Y;
            return x < from || y < from || x >= to || y >= to ? -1 : y * _side + x;
        }

        private void Neighbours(int index, Span<int> neighbours, int from, int to)
        {
            for (var dir = 0; dir < 4; dir++)
            {
                neighbours[dir] = Step(index, dir, from, to);
            }
        }

        #endregion
    }
}
