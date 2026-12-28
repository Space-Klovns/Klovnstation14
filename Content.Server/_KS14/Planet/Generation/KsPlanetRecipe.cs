using System.Linq;
using Content.Shared._KS14.Planet;
using Content.Shared.Maps;
using Content.Shared.Parallax.Biomes.Markers;
using Robust.Shared.Map;
using Robust.Shared.Noise;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     What a planet is made of: everything its prototype refers to, resolved once on the main thread, with tiles and
///         entities as indices into palettes. Only read afterwards, by any number of workers.
/// </summary>
internal sealed class KsPlanetRecipe
{
    public sealed record TileLayer(KsPlanetNoise Noise, float Threshold, bool Invert, byte Tile, HashSet<byte> Allowed);

    /// <param name="Allowed">Tiles the river may run over; empty means any.</param>
    /// <param name="ClearTiles">Tiles turned back to the base tile within <paramref name="ClearRadius"/> of the core.</param>
    public sealed record River(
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

    public sealed record EntityLayer(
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

    public sealed record Marker(
        int Salt,
        Dictionary<byte, byte> Mask,
        EntProtoId? Prototype,
        int CellSize,
        float Chance,
        int MinGroup,
        int MaxGroup,
        int MinBarrierDistance,
        int MinStationDistance);

    /// <summary>
    ///     The tile where nothing else goes. Always <see cref="KsPlanetTerrain.BaseTileIndex"/>.
    /// </summary>
    public readonly byte BaseTile;

    public readonly List<TileLayer> TileLayers = new();
    public readonly List<River> Rivers = new();
    public readonly List<EntityLayer> EntityLayers = new();
    public readonly HashSet<byte> BarrierTiles = new();
    public readonly List<Marker> Markers = new();
    public readonly bool EnsureConnectivity;
    public readonly int MinRegionSize;
    public readonly int StationClearance;

    /// <summary>
    ///     The furthest that anything keeps its distance from anything.
    /// </summary>
    public int Reach { get; private set; } = 1;

    public int[] TilePalette => _tilePalette.ToArray();
    public EntProtoId?[] EntityPalette => _entityPalette.ToArray();

    private readonly KsPlanetPrototype _proto;
    private readonly int _seed;
    private readonly ITileDefinitionManager _tileDefinitions;
    private readonly ISerializationManager _serialization;

    /// <summary>
    ///     Counts up over the layers and markers, so that each draws from dice of its own.
    /// </summary>
    private int _salt;

    private readonly List<int> _tilePalette = new();
    private readonly Dictionary<int, byte> _tileLookup = new();
    private readonly List<EntProtoId?> _entityPalette = new() { null };
    private readonly Dictionary<EntProtoId, byte> _entityLookup = new();

    /// <remarks>
    ///     The order things are read in is the order of the palettes, and of the dice each layer draws from: changing it
    ///         changes every planet.
    /// </remarks>
    public KsPlanetRecipe(
        KsPlanetPrototype proto,
        int seed,
        IPrototypeManager prototypes,
        ITileDefinitionManager tileDefinitions,
        ISerializationManager serialization)
    {
        _proto = proto;
        _seed = seed;
        _tileDefinitions = tileDefinitions;
        _serialization = serialization;

        EnsureConnectivity = proto.EnsureConnectivity;
        MinRegionSize = proto.MinRegionSize;
        StationClearance = proto.StationClearance;

        // First, so that it is KsPlanetTerrain.BaseTileIndex.
        BaseTile = Tile(proto.BaseTile);
        ReadTileLayers(proto);
        ReadRivers(proto);
        ReadEntityLayers(proto);
        BarrierTiles.UnionWith(Tiles(proto.BarrierTiles));
        ReadMarkers(proto, prototypes);
    }

    private void ReadTileLayers(KsPlanetPrototype proto)
    {
        foreach (var layer in proto.Tiles)
        {
            TileLayers.Add(new TileLayer(Noise(layer.Noise), layer.Threshold, layer.Invert, Tile(layer.Tile), Tiles(layer.AllowedTiles)));
        }
    }

    private void ReadRivers(KsPlanetPrototype proto)
    {
        foreach (var river in proto.Rivers)
        {
            Rivers.Add(new River(Noise(river.Noise),
                river.CoreThreshold,
                river.BankThreshold,
                river.BankTile is { } bank ? Tile(bank) : null,
                river.CoreTile is { } core ? Tile(core) : null,
                river.CoreEntity is { } coreEntity ? Entity(coreEntity) : KsPlanetScratch.NoEntity,
                river.Walkable,
                river.CrossingNoise is { } crossing ? Noise(crossing) : null,
                river.CrossingThreshold,
                Tiles(river.AllowedTiles),
                Tiles(river.ClearTiles),
                river.ClearRadius));

            Reach = Math.Max(Reach, river.ClearRadius);
        }
    }

    private void ReadEntityLayers(KsPlanetPrototype proto)
    {
        foreach (var layer in proto.Entities)
        {
            if (layer.Barrier && layer.MinBarrierDistance > 0)
                throw new InvalidOperationException($"Planet {_proto.ID} has a barrier layer keeping away from barriers");

            EntityLayers.Add(new EntityLayer(++_salt,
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

            Reach = Math.Max(Reach, layer.MinBarrierDistance + layer.BarrierFalloff);
        }
    }

    private void ReadMarkers(KsPlanetPrototype proto, IPrototypeManager prototypes)
    {
        foreach (var marker in proto.Markers)
        {
            var layer = prototypes.Index(marker.Layer);
            var mask = new Dictionary<byte, byte>();

            foreach (var (from, to) in layer.EntityMask)
            {
                mask[Entity(from)] = Entity(to);
            }

            var (cell, chance) = GetMarkerDensity(layer);

            Markers.Add(new Marker(++_salt,
                mask,
                layer.Prototype is { } prototype ? new EntProtoId(prototype) : (EntProtoId?) null,
                cell,
                chance,
                layer.MinGroupSize,
                layer.MaxGroupSize,
                marker.MinBarrierDistance,
                marker.MinStationDistance ?? proto.MobStationClearance));

            Reach = Math.Max(Reach, marker.MinBarrierDistance);
        }
    }

    /// <summary>
    ///     How big the cells are that a marker layer is dealt out in, and the chance that one has a group.
    /// </summary>
    private static (int Cell, float Chance) GetMarkerDensity(BiomeMarkerLayerPrototype layer)
    {
        // The same density as the biome's marker layers, per Size x Size area one group per Radius x Radius, capped;
        //      dealt out as a chance per cell. Cells are the largest power of two up to the radius, so that they
        //      tile a region exactly.
        var radius = Math.Max(1f, layer.Radius);
        var perArea = Math.Min(layer.MaxCount, (int) ((layer.Size - radius) * (layer.Size - radius) / (radius * radius)));
        var cell = 1;

        while (cell * 2 <= radius && cell * 2 <= KsPlanetRegion.Size)
        {
            cell *= 2;
        }

        var chance = Math.Min(1f, perArea * (float) (cell * cell) / (layer.Size * layer.Size));

        return (cell, chance);
    }

    private KsPlanetNoise Noise(FastNoiseLite noise)
    {
        return new KsPlanetNoise(noise, _seed, _proto.Size.X, _proto.Size.Y, _proto.Wrap, _proto.SeamBlend, _serialization);
    }

    private HashSet<byte> Tiles(IEnumerable<ProtoId<ContentTileDefinition>> ids) => ids.Select(Tile).ToHashSet();

    private byte Tile(ProtoId<ContentTileDefinition> id)
    {
        var tileId = _tileDefinitions[id].TileId;

        if (_tileLookup.TryGetValue(tileId, out var index))
            return index;

        if (_tilePalette.Count > byte.MaxValue)
            throw new InvalidOperationException($"Planet {_proto.ID} uses more than 256 tiles");

        index = (byte) _tilePalette.Count;
        _tilePalette.Add(tileId);
        _tileLookup[tileId] = index;
        return index;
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
}
