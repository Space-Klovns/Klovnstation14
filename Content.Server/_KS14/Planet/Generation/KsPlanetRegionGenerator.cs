using System.Linq;
using System.Threading;
using Content.Shared._KS14.Planet;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._KS14.Planet.Generation;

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
    private readonly KsPlanetSurface _surface;
    private readonly KsPlanetRecipe _recipe;

    /// <summary>
    ///     Ruins, in array coordinates.
    /// </summary>
    private readonly List<Box2i> _ruinBoxes;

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
        _surface = new KsPlanetSurface(proto.Size, proto.Wrap, seed, footprints);
        _recipe = new KsPlanetRecipe(proto, seed, prototypes, tileDefinitions, serialization);

        var ruins = KsPlanetRuinPlacer.Place(proto, _surface, prototypes);
        _ruinBoxes = ruins.Select(ruin => ruin.Bounds.Translated(-_surface.Origin)).ToList();
        Terrain = new KsPlanetTerrain(_surface.Width, _surface.Height, _surface.Wrap, _recipe.TilePalette, _recipe.EntityPalette, ruins);
    }

    /// <summary>
    ///     Builds one region. Safe to call from any thread, for any number of regions at once.
    /// </summary>
    public KsPlanetRegion Generate(Vector2i region, CancellationToken cancel = default)
    {
        var scratch = new KsPlanetScratch(_surface, _recipe, region);
        var terrain = new KsPlanetTerrainPass(_surface, _recipe, scratch);

        terrain.LayTiles();
        cancel.ThrowIfCancellationRequested();
        terrain.LayRivers();
        cancel.ThrowIfCancellationRequested();
        terrain.LayEntities(barrier: true);
        new KsPlanetClearingPass(_surface, _recipe, scratch, _ruinBoxes).ClearReserved();
        cancel.ThrowIfCancellationRequested();

        if (_recipe.EnsureConnectivity)
            new KsPlanetConnector(_recipe, scratch).Connect();

        cancel.ThrowIfCancellationRequested();
        terrain.MeasureBarrierDistance();
        terrain.LayEntities(barrier: false);
        cancel.ThrowIfCancellationRequested();

        var markers = new KsPlanetMarkerPass(_surface, _recipe, scratch);
        markers.PlaceMarkers();

        return new KsPlanetRegion(region, scratch.CopyRegion(scratch.Tiles), scratch.CopyRegion(scratch.Entities), markers.Placements);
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
}
