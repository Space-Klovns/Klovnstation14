using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
///     Makes planets: a map whose surface is laid out from a <see cref="KsPlanetPrototype"/> on a worker thread and then
///         streamed in around whoever is on it. Every planet, the round's or any other, goes through
///         <see cref="MakePlanet"/>.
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
        InitializePausing();
        InitializeWrap();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsPlanetDataComponent>();
        var running = 0;

        while (query.MoveNext(out var uid, out var data))
        {
            if (data.Job is { IsCompleted: true })
                FinishJob((uid, data));

            if (data.Job != null)
                running++;
        }

        // Layouts are CPU-heavy, so only a few at a time: thirty planets made at once queue up rather than starve
        // everything else on the thread pool.
        var maxJobs = _config.GetCVar(KsCCVars.PlanetMaxJobs);
        query = EntityQueryEnumerator<KsPlanetDataComponent>();

        while (running < maxJobs && query.MoveNext(out _, out var data))
        {
            if (data.Generator == null)
                continue;

            StartJob(data);
            running++;
        }

        UpdateStreaming();
    }

    /// <summary>
    ///     Makes a new map into a planet and returns it. It is a planet once its layout is ready, a second or two
    ///         later for a 1024x1024 one; <see cref="KsPlanetReadyEvent"/> is raised on it then.
    /// </summary>
    public EntityUid CreatePlanet(ProtoId<KsPlanetPrototype> proto, int? seed = null, bool runMapInit = true)
    {
        var mapUid = _map.CreateMap(out _, runMapInit);
        MakePlanet(mapUid, proto, seed);
        return mapUid;
    }

    /// <summary>
    ///     Makes a map into a planet, kept clear around the grids already on it.
    /// </summary>
    /// <param name="footprints">World tiles to keep clear and connect from. Every grid on the map, if null.</param>
    public void MakePlanet(
        EntityUid mapUid,
        ProtoId<KsPlanetPrototype> protoId,
        int? seed = null,
        IEnumerable<Box2i>? footprints = null)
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
        data.DecalNoise = proto.Decals
            .Select(d => new KsPlanetNoise(d.Noise, seed.Value, proto.Size.X, proto.Size.Y, proto.Wrap, proto.SeamBlend, _serialization))
            .ToList();

        var footprintList = footprints.ToList();
        data.Generator = new KsPlanetLayoutGenerator(proto, seed.Value, footprintList, _proto, _tileDefinitions, _serialization);

        // Streamed in ahead of the round, so that it doesn't start with every chunk around the station at once.
        if (!_map.IsInitialized(mapUid))
        {
            var radius = _config.GetCVar(KsCCVars.PlanetStartArea);

            foreach (var footprint in footprintList)
            {
                data.Pins.Add(footprint.Enlarged(radius));
            }
        }

        Log.Info($"Laying out planet {protoId} ({proto.Size.X}x{proto.Size.Y}, seed {seed}) on {ToPrettyString(mapUid)}");
    }

    /// <summary>
    ///     Whether the planet is laid out and streaming.
    /// </summary>
    public bool IsReady(Entity<KsPlanetDataComponent?> planet)
    {
        return Resolve(planet, ref planet.Comp, false) && planet.Comp.Layout != null;
    }

    /// <summary>
    ///     The planet's layout, waiting for it if it isn't done yet.
    /// </summary>
    public KsPlanetLayout? GetLayout(Entity<KsPlanetDataComponent?> planet)
    {
        if (!Resolve(planet, ref planet.Comp, false))
            return null;

        if (planet.Comp.Generator != null)
            StartJob(planet.Comp);

        if (planet.Comp.Layout == null && planet.Comp.Job != null)
        {
            Log.Warning($"Waiting for the layout of planet {ToPrettyString(planet)}");
            ((IAsyncResult) planet.Comp.Job).AsyncWaitHandle.WaitOne();
            FinishJob((planet, planet.Comp));
        }

        return planet.Comp.Layout;
    }

    /// <summary>
    ///     A random open tile of the planet's own ground, nothing on it, between two distances from a world box such as
    ///         a station's: somewhere to put someone down on foot.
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

        if (GetLayout(planet) is not { } layout)
            return false;

        var halfExtent = MathF.Max(around.Width, around.Height) / 2f;

        for (var attempt = 0; attempt < 200; attempt++)
        {
            var angle = random.NextSingle() * MathF.Tau;
            var distance = halfExtent + minDistance + random.NextSingle() * (maxDistance - minDistance);
            var point = around.Center + new System.Numerics.Vector2(MathF.Cos(angle), MathF.Sin(angle)) * distance;
            var candidate = new Vector2i((int) MathF.Floor(point.X), (int) MathF.Floor(point.Y));

            if (!layout.TryGetIndex(candidate, out var index) ||
                layout.Tiles[index] != KsPlanetLayout.BaseTileIndex ||
                layout.Entities[index] != 0)
            {
                continue;
            }

            tile = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Every planet and what it is doing, for admins profiling them.
    /// </summary>
    public List<KsPlanetStatus> GetStatuses()
    {
        var statuses = new List<KsPlanetStatus>();
        var query = EntityQueryEnumerator<KsPlanetDataComponent, KsPlanetComponent>();

        while (query.MoveNext(out var uid, out var data, out var planet))
        {
            statuses.Add(new KsPlanetStatus(uid,
                data.Prototype,
                planet.Size,
                data.Layout != null,
                data.Loaded.Count,
                _map.IsPaused(uid)));
        }

        return statuses;
    }

    private static void Validate(KsPlanetPrototype proto)
    {
        if (proto.Size.X <= 0 || proto.Size.Y <= 0 ||
            proto.Size.X % KsPlanetPrototype.SizeStep != 0 || proto.Size.Y % KsPlanetPrototype.SizeStep != 0 ||
            proto.Size.X > KsPlanetPrototype.MaxSize || proto.Size.Y > KsPlanetPrototype.MaxSize)
        {
            throw new ArgumentException(
                $"Planet {proto.ID} is {proto.Size}: each side must be a multiple of {KsPlanetPrototype.SizeStep} up to {KsPlanetPrototype.MaxSize}");
        }
    }

    private static void StartJob(KsPlanetDataComponent data)
    {
        var generator = data.Generator!;
        data.Generator = null;
        data.Cancel = new CancellationTokenSource();
        var token = data.Cancel.Token;
        data.Job = Task.Run(() => generator.Generate(token), token);
    }

    private void FinishJob(Entity<KsPlanetDataComponent> planet)
    {
        var job = planet.Comp.Job;

        if (job == null)
            return;

        planet.Comp.Job = null;
        planet.Comp.Cancel?.Dispose();
        planet.Comp.Cancel = null;

        if (job.IsCanceled)
            return;

        if (job.Exception is { } exception)
        {
            Log.Error($"Failed to lay out planet {ToPrettyString(planet)}: {exception}");
            return;
        }

        // The job has finished, so this doesn't wait.
#pragma warning disable RA0004
        var layout = job.Result;
#pragma warning restore RA0004
        planet.Comp.Layout = layout;
        Log.Info($"Planet {ToPrettyString(planet)} laid out");

        var ev = new KsPlanetReadyEvent(layout);
        RaiseLocalEvent(planet, ref ev);

        // Laid out with nobody there yet: wait paused. The first loader wakes it.
        if (!_active.Contains(planet))
            TryPauseEmpty(planet);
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
    ///     The round is starting: make sure the planet is laid out and the area around the station is in.
    /// </summary>
    private void OnMapInit(Entity<KsPlanetDataComponent> planet, ref MapInitEvent args)
    {
        GetLayout(planet.AsNullable());
        FlushPins(planet);
        planet.Comp.Pins.Clear();
    }

    private void OnShutdown(Entity<KsPlanetDataComponent> planet, ref ComponentShutdown args)
    {
        planet.Comp.Generator = null;
        planet.Comp.Cancel?.Cancel();
        planet.Comp.Cancel = null;
        planet.Comp.Job = null;
        planet.Comp.Layout = null;
        _active.Remove(planet);
    }
}

public readonly record struct KsPlanetStatus(
    EntityUid Map,
    ProtoId<KsPlanetPrototype> Prototype,
    Vector2i Size,
    bool Ready,
    int LoadedChunks,
    bool Paused);
