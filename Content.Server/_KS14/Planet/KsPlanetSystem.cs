using System.Linq;
using Content.Server.GameTicking;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Planet;
using Content.Shared.Maps;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization.Manager;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Makes planets: a map whose surface is generated from a <see cref="KsPlanetPrototype"/> region by region, on
///         workers, as players come near, and streamed in around them. Every planet, the round's or any other, goes
///         through <see cref="MakePlanet"/>; making one does no terrain work at all, so hundreds can exist at once.
/// </summary>
public sealed partial class KsPlanetSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitions = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PreGameMapLoad>(OnPreGameMapLoad);
        SubscribeLocalEvent<PostGameMapLoad>(OnPostGameMapLoad);
        SubscribeLocalEvent<KsPlanetDataComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<KsPlanetDataComponent, ComponentShutdown>(OnShutdown);

        InitializeStreaming();
        InitializeRegions();
        InitializePausing();
        InitializeWrap();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _streamWatch.Restart();
        UpdateStreaming();
        UpdateRegions();

        var elapsed = _streamWatch.Elapsed.TotalMilliseconds;
        Stats.StreamingTicks++;
        Stats.StreamingMillisecondsTotal += elapsed;
        Stats.StreamingMillisecondsMax = Math.Max(Stats.StreamingMillisecondsMax, elapsed);
        SampleStats();
    }

    /// <summary>
    ///     Makes a new map into a planet and returns it, ready at once: its ground is generated as players reach it.
    /// </summary>
    public EntityUid CreatePlanet(
        ProtoId<KsPlanetPrototype> proto,
        int? seed = null,
        bool runMapInit = true,
        bool? pauseWhenEmpty = null)
    {
        var mapUid = _map.CreateMap(out _, runMapInit);
        MakePlanet(mapUid, proto, seed, pauseWhenEmpty: pauseWhenEmpty);
        return mapUid;
    }

    /// <summary>
    ///     Makes a map into a planet, kept clear around the grids already on it.
    /// </summary>
    /// <param name="footprints">World tiles to keep clear and connect from. Every grid on the map, if null.</param>
    /// <param name="pauseWhenEmpty">Overrides <see cref="KsPlanetPrototype.PauseWhenEmpty"/>.</param>
    public void MakePlanet(
        EntityUid mapUid,
        ProtoId<KsPlanetPrototype> protoId,
        int? seed = null,
        IEnumerable<Box2i>? footprints = null,
        bool? pauseWhenEmpty = null)
    {
        var proto = _proto.Index(protoId);
        Validate(proto);

        seed ??= _random.Next();
        footprints ??= GridFootprints(mapUid);

        EnsureComp<MapGridComponent>(mapUid);
        EntityManager.AddComponents(mapUid, proto.MapComponents);

        var planet = EnsureComp<KsPlanetComponent>(mapUid);
        planet.Prototype = protoId;
        planet.Size = proto.Size;
        planet.Wrap = proto.Wrap;
        Dirty(mapUid, planet);

        var data = EnsureComp<KsPlanetDataComponent>(mapUid);
        data.Prototype = protoId;
        data.Seed = seed.Value;
        data.PauseWhenEmpty = pauseWhenEmpty;
        data.DecalNoise = proto.Decals
            .Select(d => new KsPlanetNoise(d.Noise, seed.Value, proto.Size.X, proto.Size.Y, proto.Wrap, proto.SeamBlend, _serialization))
            .ToList();

        var footprintList = footprints.ToList();
        data.Generator = new KsPlanetRegionGenerator(proto, seed.Value, footprintList, _proto, _tileDefinitions, _serialization);
        data.Terrain = data.Generator.Terrain;

        // Streamed in ahead of the round, so that it doesn't start with every chunk around the station at once.
        if (!_map.IsInitialized(mapUid))
        {
            var radius = _config.GetCVar(KsCCVars.PlanetStartArea);

            foreach (var footprint in footprintList)
            {
                data.Pins.Add(footprint.Enlarged(radius));
            }
        }

        Log.Info($"Made planet {protoId} ({proto.Size.X}x{proto.Size.Y}, seed {seed}) on {ToPrettyString(mapUid)}");

        var ev = new KsPlanetReadyEvent(data.Terrain);
        RaiseLocalEvent(mapUid, ref ev);

        // Nobody there yet: wait paused. The first loader wakes it.
        if (!_active.Contains(mapUid))
            TryPauseEmpty((mapUid, data));
    }

    /// <summary>
    ///     Whether the map is a planet.
    /// </summary>
    public bool IsReady(Entity<KsPlanetDataComponent?> planet)
    {
        return Resolve(planet, ref planet.Comp, false) && planet.Comp.Terrain != null;
    }

    /// <summary>
    ///     The planet's terrain: its shape, palettes, ruins and whichever regions are held.
    /// </summary>
    public KsPlanetTerrain? GetTerrain(Entity<KsPlanetDataComponent?> planet)
    {
        return Resolve(planet, ref planet.Comp, false) ? planet.Comp.Terrain : null;
    }

    /// <summary>
    ///     A random open tile of the planet's own ground, nothing on it, between two distances from the edge of a world
    ///         box such as a station's, from which the box can be walked to without breaking anything: somewhere to put
    ///         someone down on foot. Generates the regions it looks at if it must.
    /// </summary>
    public bool TryFindOpenTile(
        Entity<KsPlanetDataComponent?> planet,
        Box2 around,
        float minDistance,
        float maxDistance,
        System.Random random,
        out Vector2i tile)
    {
        tile = default;

        if (!Resolve(planet, ref planet.Comp, false) || planet.Comp.Terrain is not { } terrain)
            return false;

        // Everything a spot or its walk can touch, built now, once.
        var area = around.Enlarged(maxDistance + 2f);
        var areaTiles = new Box2i(
            (int) MathF.Floor(area.Left), (int) MathF.Floor(area.Bottom),
            (int) MathF.Ceiling(area.Right), (int) MathF.Ceiling(area.Top));

        EnsureRegionsIn(planet, areaTiles);

        for (var attempt = 0; attempt < 300; attempt++)
        {
            var candidate = new Vector2i(
                random.Next(areaTiles.Left, areaTiles.Right),
                random.Next(areaTiles.Bottom, areaTiles.Top));
            var centre = (System.Numerics.Vector2) candidate + new System.Numerics.Vector2(0.5f);
            var distance = DistanceToBox(centre, around);

            if (distance < minDistance || distance > maxDistance ||
                !IsOpen(terrain, candidate, requireBase: true) ||
                !CanWalkTo(terrain, candidate, around, areaTiles))
            {
                continue;
            }

            tile = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Makes sure every region under a box of world tiles is held, building any that aren't here and now, so that
    ///         <see cref="KsPlanetTerrain.TryGet"/> answers for the whole box.
    /// </summary>
    public void EnsureRegionsIn(Entity<KsPlanetDataComponent?> planet, Box2i area)
    {
        if (!Resolve(planet, ref planet.Comp, false) || planet.Comp.Terrain is not { } terrain)
            return;

        for (var y = area.Bottom; y < area.Top; y += KsPlanetRegion.Size / 2)
        {
            for (var x = area.Left; x < area.Right; x += KsPlanetRegion.Size / 2)
            {
                EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(x, y));
            }

            EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(area.Right - 1, y));
        }

        EnsureRegionAt((planet, planet.Comp), terrain, new Vector2i(area.Left, area.Top - 1));
        EnsureRegionAt((planet, planet.Comp), terrain, area.TopRight - Vector2i.One);
    }

    private void EnsureRegionAt(Entity<KsPlanetDataComponent> planet, KsPlanetTerrain terrain, Vector2i tile)
    {
        if (terrain.TryGetRegionIndex(terrain.WrapTile(tile), out var region))
            EnsureRegion(planet, region);
    }

    private static float DistanceToBox(System.Numerics.Vector2 point, Box2 box)
    {
        var dx = MathF.Max(MathF.Max(box.Left - point.X, point.X - box.Right), 0f);
        var dy = MathF.Max(MathF.Max(box.Bottom - point.Y, point.Y - box.Top), 0f);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    ///     Whether nothing the layout puts down stands on a tile: no rock, tree or river.
    /// </summary>
    private static bool IsOpen(KsPlanetTerrain terrain, Vector2i tile, bool requireBase)
    {
        return terrain.TryGet(terrain.WrapTile(tile), out var tileValue, out var entityValue) &&
               entityValue == 0 &&
               (!requireBase || tileValue == KsPlanetTerrain.BaseTileIndex);
    }

    /// <summary>
    ///     Whether the box can be reached from a tile over open layout ground, staying inside <paramref name="limit"/>.
    /// </summary>
    private static bool CanWalkTo(KsPlanetTerrain terrain, Vector2i from, Box2 box, Box2i limit)
    {
        var goal = box.Enlarged(1f);
        var seen = new HashSet<Vector2i> { from };
        var frontier = new Queue<Vector2i>();
        frontier.Enqueue(from);
        var steps = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) };

        while (frontier.TryDequeue(out var tile))
        {
            if (goal.Contains((System.Numerics.Vector2) tile + new System.Numerics.Vector2(0.5f)))
                return true;

            foreach (var step in steps)
            {
                var next = tile + step;

                if (!limit.Contains(next) || !seen.Add(next) || !IsOpen(terrain, next, requireBase: false))
                    continue;

                frontier.Enqueue(next);
            }
        }

        return false;
    }

    /// <summary>
    ///     Every planet and what it is doing, for admins profiling them.
    /// </summary>
    public List<KsPlanetStatus> GetStatuses()
    {
        var statuses = new List<KsPlanetStatus>();
        // Paused ones too: most idle planets are.
        var query = AllEntityQuery<KsPlanetDataComponent, KsPlanetComponent>();

        while (query.MoveNext(out var uid, out var data, out var planet))
        {
            statuses.Add(new KsPlanetStatus(uid,
                data.Prototype,
                planet.Size,
                data.Terrain?.Regions.Count ?? 0,
                data.Loaded.Count,
                _map.IsPaused(uid)));
        }

        return statuses;
    }

    private static void Validate(KsPlanetPrototype proto)
    {
        if (proto.Size.X <= 0 || proto.Size.Y <= 0 ||
            proto.Size.X % KsPlanetRegionGenerator.RegionSize != 0 || proto.Size.Y % KsPlanetRegionGenerator.RegionSize != 0 ||
            proto.Size.X > KsPlanetPrototype.MaxSize || proto.Size.Y > KsPlanetPrototype.MaxSize)
        {
            throw new ArgumentException(
                $"Planet {proto.ID} is {proto.Size}: each side must be a multiple of {KsPlanetRegionGenerator.RegionSize} up to {KsPlanetPrototype.MaxSize}");
        }
    }

    /// <summary>
    ///     World tiles under every grid on the map but the map's own.
    /// </summary>
    private List<Box2i> GridFootprints(EntityUid mapUid)
    {
        var footprints = new List<Box2i>();
        var mapId = Transform(mapUid).MapID;

        foreach (var grid in _map.GetAllGrids(mapId))
        {
            if (grid.Owner == mapUid)
                continue;

            var aabb = _transform.GetWorldMatrix(grid).TransformBox(grid.Comp.LocalAABB);
            footprints.Add(new Box2i(
                (int) MathF.Floor(aabb.Left),
                (int) MathF.Floor(aabb.Bottom),
                (int) MathF.Ceiling(aabb.Right),
                (int) MathF.Ceiling(aabb.Top)));
        }

        return footprints;
    }

    /// <summary>
    ///     The planet a game map goes on: its own, or the one <see cref="KsCCVars.PlanetForce"/> names.
    /// </summary>
    private ProtoId<KsPlanetPrototype>? PlanetFor(GameMapPrototype map)
    {
        if (map.KsPlanet is { } own)
            return own;

        var forced = _config.GetCVar(KsCCVars.PlanetForce);

        if (forced == string.Empty)
            return null;

        if (_proto.HasIndex<KsPlanetPrototype>(forced))
            return forced;

        Log.Error($"{KsCCVars.PlanetForce.Name} names no planet: {forced}");
        return null;
    }

    /// <summary>
    ///     Grids going onto a planet keep the rotation they were saved with, and aren't thrown somewhere at random: they
    ///         are centred on the origin once loaded.
    /// </summary>
    private void OnPreGameMapLoad(PreGameMapLoad ev)
    {
        if (PlanetFor(ev.GameMap) == null)
            return;

        ev.Rotation = Angle.Zero;
        ev.Offset = System.Numerics.Vector2.Zero;
    }

    /// <summary>
    ///     A game map with a planet: centre its grids on the origin and lay the planet out around them. The map may be a
    ///         grid file or a whole map, whose map entity then becomes the planet's surface.
    /// </summary>
    private void OnPostGameMapLoad(PostGameMapLoad ev)
    {
        if (PlanetFor(ev.GameMap) is not { } planet)
            return;

        var mapUid = _map.GetMap(ev.Map);
        var bounds = new Box2();
        var first = true;

        foreach (var grid in ev.Grids)
        {
            if (grid == mapUid || !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            var aabb = _transform.GetWorldMatrix(grid).TransformBox(gridComp.LocalAABB);
            bounds = first ? aabb : bounds.Union(aabb);
            first = false;
        }

        if (!first)
        {
            var offset = -bounds.Center;
            offset = new System.Numerics.Vector2(MathF.Round(offset.X), MathF.Round(offset.Y));

            foreach (var grid in ev.Grids)
            {
                if (grid == mapUid)
                    continue;

                var xform = Transform(grid);
                _transform.SetWorldPosition((grid, xform), _transform.GetWorldPosition(xform) + offset);
            }
        }

        var seed = _config.GetCVar(KsCCVars.PlanetSeed);
        MakePlanet(mapUid, planet, seed == 0 ? null : seed);
    }

    /// <summary>
    ///     The round is starting: make sure the area around the station is in. Only the regions under it are waited
    ///         for, never the planet.
    /// </summary>
    private void OnMapInit(Entity<KsPlanetDataComponent> planet, ref MapInitEvent args)
    {
        FlushPins(planet);
        planet.Comp.Pins.Clear();
    }

    private void OnShutdown(Entity<KsPlanetDataComponent> planet, ref ComponentShutdown args)
    {
        foreach (var (_, cancel) in planet.Comp.Building.Values)
        {
            cancel.Cancel();
        }

        planet.Comp.Building.Clear();
        planet.Comp.Generator = null;
        planet.Comp.Terrain = null;
        _active.Remove(planet);
    }
}

/// <param name="Regions">Regions of terrain held: 32 KB each.</param>
public readonly record struct KsPlanetStatus(
    EntityUid Map,
    ProtoId<KsPlanetPrototype> Prototype,
    Vector2i Size,
    int Regions,
    int LoadedChunks,
    bool Paused);
