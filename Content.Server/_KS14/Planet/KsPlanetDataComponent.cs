using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Planet.Generation;
using Content.Shared._KS14.Planet;
using Content.Shared.Decals;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet;

/// <summary>
///     The server's side of a planet: its terrain, held region by region, and what of it is streamed in.
/// </summary>
/// <remarks>
///     Nothing here is saved. A saved planet would want its seed, prototype, grid footprints and
///         <see cref="Modified"/>, and the rest rebuilt from those, as regions already are whenever they are dropped.
/// </remarks>
[RegisterComponent, Access(typeof(KsPlanetSystem))]
public sealed partial class KsPlanetDataComponent : Component
{
    [ViewVariables]
    public ProtoId<KsPlanetPrototype> Prototype;

    [ViewVariables]
    public int Seed;

    /// <summary>
    ///     Builds the planet's regions. Made with the planet, and only read afterwards, by any number of workers.
    /// </summary>
    public KsPlanetRegionGenerator? Generator;

    /// <summary>
    ///     The regions held, and the planet's shape and palettes.
    /// </summary>
    public KsPlanetTerrain? Terrain;

    /// <summary>
    ///     Regions being built on workers.
    /// </summary>
    public readonly Dictionary<Vector2i, (Task<KsPlanetRegion> Task, CancellationTokenSource Cancel)> Building = new();

    /// <summary>
    ///     Whether this system paused the planet's map for being empty, and so may unpause it.
    /// </summary>
    [ViewVariables]
    public bool PausedEmpty;

    /// <summary>
    ///     Overrides <see cref="KsPlanetPrototype.PauseWhenEmpty"/>, for a planet whose map something else keeps running or
    ///         pauses itself: an expedition's, whose timer must keep going with nobody there.
    /// </summary>
    [ViewVariables]
    public bool? PauseWhenEmpty;

    /// <summary>
    ///     Per-planet copies of the decal noises, for the streaming system alone.
    /// </summary>
    public List<KsPlanetNoise> DecalNoise = new();

    /// <summary>
    ///     World tiles kept streamed in although nobody is there: the start area before the round begins.
    /// </summary>
    [ViewVariables]
    public List<Box2i> Pins = new();

    [ViewVariables]
    public readonly Dictionary<Vector2i, KsPlanetChunk> Loaded = new();

    /// <summary>
    ///     Tiles, by chunk, that are no longer the layout's: something was built, mined, moved or spawned there.
    ///         Streaming never touches them again.
    /// </summary>
    [ViewVariables]
    public readonly Dictionary<Vector2i, HashSet<Vector2i>> Modified = new();

    /// <summary>
    ///     <see cref="KsPlanetPlacement.Id"/>s already spawned. They are never spawned again, whatever became of them.
    /// </summary>
    public readonly HashSet<int> SpawnedPlacements = new();

    /// <summary>
    ///     <see cref="KsPlanetRuinPlacement.Id"/>s being built or built.
    /// </summary>
    public readonly HashSet<int> StartedRuins = new();

    /// <summary>
    ///     Ruins still being built. Their chunks wait for them.
    /// </summary>
    public readonly Dictionary<int, Task> BuildingRuins = new();

    /// <summary>
    ///     The doorway pairs along streamed edge chunks of a wrapping planet, by edge (0 south and north, 1 west and
    ///         east) and column or row.
    /// </summary>
    public readonly Dictionary<Vector2i, (EntityUid A, EntityUid B)> Seams = new();

    /// <summary>
    ///     Stand-ins past the opposite edges for solid things near an edge, by the thing they stand in for.
    /// </summary>
    public readonly Dictionary<EntityUid, List<EntityUid>> Proxies = new();
}

public sealed class KsPlanetChunk
{
    /// <summary>
    ///     Entities this chunk spawned from the layout, and the tile each was spawned on.
    /// </summary>
    public readonly Dictionary<EntityUid, Vector2i> Entities = new();

    public readonly Dictionary<DecalIndex, Vector2i> Decals = new();

    /// <summary>
    ///     When the chunk goes, if no loader comes back first.
    /// </summary>
    public TimeSpan? UnloadAt;

    /// <summary>
    ///     How many of the chunk's tiles have had their entity and decals put down. Its tiles go in at once; what stands
    ///         on them is filled in a slice at a time, under the streaming budget.
    /// </summary>
    public int Filled;

    /// <summary>
    ///     Whether the chunk's one-off spawns (mobs, geysers) are done, which comes after every tile.
    /// </summary>
    public bool PlacementsDone;

    public bool Complete => PlacementsDone;
}

/// <summary>
///     Raised on a planet's map once it is made: its terrain can be asked for from then on, region by region.
/// </summary>
[ByRefEvent]
public readonly record struct KsPlanetReadyEvent(KsPlanetTerrain Terrain);
