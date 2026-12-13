using Content.Shared.Maps;
using Content.Shared.Parallax.Biomes.Layers;
using Content.Shared.Parallax.Biomes.Markers;
using Robust.Shared.Noise;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype.Array;

namespace Content.Shared._KS14.Planet;

/// <summary>
///     Everything needed to generate one planet: its size, its terrain, and the components its map gets.
///     The terrain is laid out once, on a worker thread, and then streamed in around whoever is on the planet.
/// </summary>
[Prototype]
public sealed partial class KsPlanetPrototype : IPrototype, IInheritingPrototype
{
    /// <summary>
    ///     Largest side a planet can have. Above this the whole-map passes (connectivity, barrier distance) would want
    ///         building region by region.
    /// </summary>
    public const int MaxSize = 4096;

    /// <summary>
    ///     A side must be a multiple of this, so that the planet's edges fall on streaming chunk edges.
    /// </summary>
    public const int SizeStep = 32;

    [IdDataField]
    public string ID { get; private set; } = default!;

    [ParentDataField(typeof(AbstractPrototypeIdArraySerializer<KsPlanetPrototype>))]
    public string[]? Parents { get; private set; }

    [AbstractDataField]
    public bool Abstract { get; private set; }

    /// <summary>
    ///     Width and height in tiles, centred on the map origin. Each must be a multiple of <see cref="SizeStep"/>,
    ///         and no more than <see cref="MaxSize"/>.
    /// </summary>
    [DataField]
    public Vector2i Size = new(1024, 1024);

    /// <summary>
    ///     Whether the planet wraps around: leaving one edge brings you in from the opposite one. The terrain is made to
    ///         continue across the edges either way, so turning this off only stops the crossing.
    /// </summary>
    [DataField]
    public bool Wrap = true;

    /// <summary>
    ///     How many tiles from each edge the noise is blended with the noise past the opposite edge, so that the terrain
    ///         continues across it.
    /// </summary>
    [DataField]
    public int SeamBlend = 64;

    /// <summary>
    ///     Tile everywhere nothing else is put.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> BaseTile;

    /// <summary>
    ///     Tiles laid over the base tile, in order; a later layer goes over an earlier one.
    /// </summary>
    [DataField]
    public List<KsPlanetTileLayer> Tiles = new();

    [DataField]
    public List<KsPlanetRiver> Rivers = new();

    /// <summary>
    ///     Rocks, trees and anything else that sits on a tile, in order. A tile holds at most one. Layers that are
    ///         <see cref="KsPlanetEntityLayer.Barrier"/> are all placed before any that are not, since those keep their
    ///         distance from barriers.
    /// </summary>
    [DataField]
    public List<KsPlanetEntityLayer> Entities = new();

    /// <summary>
    ///     Tiles that flora and mobs keep their distance from, as they do from barrier entities: open ice, lava.
    /// </summary>
    [DataField]
    public List<ProtoId<ContentTileDefinition>> BarrierTiles = new();

    /// <summary>
    ///     Whether every walkable area at least <see cref="MinRegionSize"/> tiles big is made reachable from the station,
    ///         by cutting a path through the fewest barriers that will do.
    /// </summary>
    [DataField]
    public bool EnsureConnectivity = true;

    [DataField]
    public int MinRegionSize = 32;

    /// <summary>
    ///     Grass and the like. Worked out as each chunk streams in, so they cost no memory while nobody is near.
    /// </summary>
    [DataField]
    public List<BiomeDecalLayer> Decals = new();

    /// <summary>
    ///     Ore veins, mobs, geysers. Ore layers swap barrier rock for their ore; the rest spawn on open ground.
    /// </summary>
    [DataField]
    public List<KsPlanetMarker> Markers = new();

    /// <summary>
    ///     Tiles around every grid on the map at generation, the station included, kept clear of rocks, flora and rivers.
    /// </summary>
    [DataField]
    public int StationClearance = 6;

    /// <summary>
    ///     How close to a grid on the map at generation a marker spawning on open ground (a mob) may be, unless the marker
    ///         says otherwise.
    /// </summary>
    [DataField]
    public int MobStationClearance = 32;

    /// <summary>
    ///     Ruins to choose from, by weight.
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<KsPlanetRuinPrototype>, float> Ruins = new();

    [DataField]
    public int MinRuins;

    [DataField]
    public int MaxRuins;

    /// <summary>
    ///     Whether the planet's map is paused while nobody is on it, freezing whatever was left there. A planet holding a
    ///         station is never paused.
    /// </summary>
    [DataField]
    public bool PauseWhenEmpty = true;

    /// <summary>
    ///     Added to the planet's map: its air, light, gravity, day cycle.
    /// </summary>
    [DataField]
    public ComponentRegistry MapComponents = new();
}

[DataDefinition]
public sealed partial class KsPlanetTileLayer
{
    [DataField(required: true)]
    public ProtoId<ContentTileDefinition> Tile;

    [DataField(required: true)]
    public FastNoiseLite Noise = new(0);

    [DataField]
    public float Threshold = 0.5f;

    [DataField]
    public bool Invert;

    /// <summary>
    ///     Tiles this may go over. Empty means any.
    /// </summary>
    [DataField]
    public List<ProtoId<ContentTileDefinition>> AllowedTiles = new();
}

/// <summary>
///     A river: the ridges of <see cref="Noise"/>. Where the noise passes <see cref="BankThreshold"/> the tile becomes
///         <see cref="BankTile"/>, and where it passes <see cref="CoreThreshold"/> it becomes the river proper, unless
///         <see cref="CrossingNoise"/> passes <see cref="CrossingThreshold"/> there, which leaves a crossing of bank.
/// </summary>
[DataDefinition]
public sealed partial class KsPlanetRiver
{
    /// <summary>
    ///     Usually ridged noise, whose ridges draw the river's course.
    /// </summary>
    [DataField(required: true)]
    public FastNoiseLite Noise = new(0);

    [DataField]
    public float CoreThreshold = 0.95f;

    [DataField]
    public float BankThreshold = 0.9f;

    [DataField]
    public ProtoId<ContentTileDefinition>? BankTile;

    [DataField]
    public ProtoId<ContentTileDefinition>? CoreTile;

    /// <summary>
    ///     Spawned along the river proper. A river with one is a barrier that crossings and, unless it is
    ///         <see cref="Walkable"/>, connectivity cut through.
    /// </summary>
    [DataField]
    public EntProtoId? CoreEntity;

    /// <summary>
    ///     Whether <see cref="CoreEntity"/> can be walked through, as water can. It still keeps flora and mobs back, but
    ///         no path is cut through it.
    /// </summary>
    [DataField]
    public bool Walkable;

    /// <summary>
    ///     Where this passes <see cref="CrossingThreshold"/>, the river proper is left out. Lower frequency gives longer
    ///         stretches of river between longer crossings.
    /// </summary>
    [DataField]
    public FastNoiseLite? CrossingNoise;

    [DataField]
    public float CrossingThreshold = 0.6f;

    /// <summary>
    ///     Tiles the river may run over. Empty means any.
    /// </summary>
    [DataField]
    public List<ProtoId<ContentTileDefinition>> AllowedTiles = new();

    /// <summary>
    ///     Tiles that mustn't lie within <see cref="ClearRadius"/> of the river proper, such as ice beside plasma. They
    ///         are turned back to the planet's base tile.
    /// </summary>
    [DataField]
    public List<ProtoId<ContentTileDefinition>> ClearTiles = new();

    /// <summary>
    ///     Tiles, walking, from the river proper within which <see cref="ClearTiles"/> are cleared.
    /// </summary>
    [DataField]
    public int ClearRadius;
}

/// <summary>
///     Entities placed where <see cref="Noise"/> passes <see cref="Threshold"/>, thinned by <see cref="Density"/>, and
///         kept back from barriers and from the edge of their own area.
/// </summary>
[DataDefinition]
public sealed partial class KsPlanetEntityLayer
{
    [DataField(required: true)]
    public List<EntProtoId> Entities = new();

    [DataField]
    public List<ProtoId<ContentTileDefinition>> AllowedTiles = new();

    /// <summary>
    ///     Decides where the layer's area is: rock fields, forests.
    /// </summary>
    [DataField(required: true)]
    public FastNoiseLite Noise = new(0);

    [DataField]
    public float Threshold = 0.5f;

    [DataField]
    public bool Invert;

    /// <summary>
    ///     Chance a tile inside the area gets an entity, from 0 to 1.
    /// </summary>
    [DataField]
    public float Density = 1f;

    /// <summary>
    ///     How far past <see cref="Threshold"/>, in noise units, density takes to build up to full, so that an area thins
    ///         out towards its edge rather than stopping dead. 0 is a hard edge.
    /// </summary>
    [DataField]
    public float EdgeFalloff;

    /// <summary>
    ///     Whether this blocks walking (rock) and so is something flora and mobs keep away from. A barrier layer can't keep
    ///         a distance from barriers itself.
    /// </summary>
    [DataField]
    public bool Barrier;

    /// <summary>
    ///     For a <see cref="Barrier"/> layer that can be walked through, such as ponds: flora and mobs still keep their
    ///         distance from it, but no path is cut through it.
    /// </summary>
    [DataField]
    public bool Walkable;

    /// <summary>
    ///     Tiles from the nearest barrier (entity or <see cref="KsPlanetPrototype.BarrierTiles"/>) inside which nothing of
    ///         this layer is placed.
    /// </summary>
    [DataField]
    public int MinBarrierDistance;

    /// <summary>
    ///     Tiles past <see cref="MinBarrierDistance"/> over which density builds up to full.
    /// </summary>
    [DataField]
    public int BarrierFalloff;
}

[DataDefinition]
public sealed partial class KsPlanetMarker
{
    [DataField(required: true)]
    public ProtoId<BiomeMarkerLayerPrototype> Layer;

    /// <summary>
    ///     Tiles from the nearest barrier inside which this doesn't spawn. Only for markers on open ground.
    /// </summary>
    [DataField]
    public int MinBarrierDistance;

    /// <summary>
    ///     Overrides <see cref="KsPlanetPrototype.MobStationClearance"/> for a marker on open ground.
    /// </summary>
    [DataField]
    public int? MinStationDistance;
}
