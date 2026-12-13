using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Atmos;
using Content.Server._KS14.Extraction.Dressing;
using Content.Server._KS14.Extraction.Doors;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation.Exits;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Security;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Procedural;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Light.Components;
using Content.Shared.Parallax;
using Content.Shared.Procedural;
using Content.Shared.Tiles;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Server.GameObjects;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Makes one raid map: a paused map with the theme's air, light and parallax, and on it the facility, a grid of its
///         own with gravity, pinned in place, that the theme's dungeon is generated on; then its layout is worked out,
///         its tiles locked and its rooms populated. A map whose layout fails is deleted and generated again from
///         the next seed, up to the theme's number of attempts; the result is null if none worked.
/// </summary>
/// <remarks>
///     The map is deleted here, not left to the caller, on every way out but success, cancellation included: a
///         cancelled job still waits for the dungeon it started (that job cannot be cancelled from here, and deleting
///         its grid under it would break it), then deletes the map once it is next run. An attempt that throws
///         costs that attempt only: its map is deleted and the next seed is tried.
///     Spread over ticks: the dungeon is a job of its own, the stages after it suspend between them when out of time,
///         and the population spawns at most <see cref="PopulationSpawnsPerTick"/> things a tick.
/// </remarks>
public sealed class KsRaidGenerationJob : Job<EntityUid?>
{
    /// <summary>
    ///     The most NPCs, loot and lights the population spawns in one tick: an NPC with its gear is many entities,
    ///         and a large raid holds a few hundred of them.
    /// </summary>
    public const int PopulationSpawnsPerTick = 8;

    private static readonly LocId MapName = "ks-extraction-raid-map-name";
    private static readonly LocId GridName = "ks-extraction-raid-grid-name";

    private readonly IEntityManager _entityManager;
    private readonly IPrototypeManager _prototypeManager;
    private readonly ILocalizationManager _localizationManager;
    private readonly ISawmill _sawmill;
    private readonly SharedMapSystem _mapSystem;
    private readonly MetaDataSystem _metaDataSystem;
    private readonly AtmosphereSystem _atmosphereSystem;
    private readonly DungeonSystem _dungeonSystem;
    private readonly ShuttleSystem _shuttleSystem;
    private readonly ProtectedGridSystem _protectedGridSystem;
    private readonly KsRaidLayoutSystem _layoutSystem;
    private readonly KsRaidPopulationSystem _populationSystem;
    private readonly KsRaidPowerSystem _powerSystem;
    private readonly KsRaidSecuritySystem _securitySystem;
    private readonly KsRaidHazardSystem _hazardSystem;
    private readonly KsRaidBreachSystem _breachSystem;
    private readonly KsRaidFootprintSystem _footprintSystem;
    private readonly KsRaidGrimeSystem _grimeSystem;
    private readonly KsRaidDoorSystem _doorSystem;
    private readonly KsRaidWallMountSystem _wallMountSystem;
    private readonly KsRaidExitCargoSystem _exitCargoSystem;
    private readonly Func<Task> _nextTick;

    public readonly EntityUid RuleUid;
    private readonly ProtoId<KsRaidThemePrototype> _themeId;
    /// <summary>
    ///     The dungeon config for an attempt, given the special rooms it asks for (empty: none).
    /// </summary>
    private readonly Func<List<KsSpecialRoomRequest>, DungeonConfig> _dungeonConfig;
    private readonly EntProtoId? _extractionPoint;
    private readonly int _seed;
    private readonly int _raidIndex;

    public KsRaidGenerationJob(
        double maxTime,
        IEntityManager entityManager,
        IPrototypeManager prototypeManager,
        ILocalizationManager localizationManager,
        ISawmill sawmill,
        SharedMapSystem mapSystem,
        MetaDataSystem metaDataSystem,
        AtmosphereSystem atmosphereSystem,
        DungeonSystem dungeonSystem,
        ShuttleSystem shuttleSystem,
        ProtectedGridSystem protectedGridSystem,
        KsRaidLayoutSystem layoutSystem,
        KsRaidPopulationSystem populationSystem,
        KsRaidPowerSystem powerSystem,
        KsRaidSecuritySystem securitySystem,
        KsRaidHazardSystem hazardSystem,
        KsRaidBreachSystem breachSystem,
        KsRaidFootprintSystem footprintSystem,
        KsRaidGrimeSystem grimeSystem,
        KsRaidDoorSystem doorSystem,
        KsRaidWallMountSystem wallMountSystem,
        KsRaidExitCargoSystem exitCargoSystem,
        Func<Task> nextTick,
        EntityUid ruleUid,
        ProtoId<KsRaidThemePrototype> themeId,
        Func<List<KsSpecialRoomRequest>, DungeonConfig> dungeonConfig,
        EntProtoId? extractionPoint,
        int seed,
        int raidIndex,
        CancellationToken cancellation) : base(maxTime, cancellation)
    {
        _entityManager = entityManager;
        _prototypeManager = prototypeManager;
        _localizationManager = localizationManager;
        _sawmill = sawmill;
        _mapSystem = mapSystem;
        _metaDataSystem = metaDataSystem;
        _atmosphereSystem = atmosphereSystem;
        _dungeonSystem = dungeonSystem;
        _shuttleSystem = shuttleSystem;
        _protectedGridSystem = protectedGridSystem;
        _layoutSystem = layoutSystem;
        _populationSystem = populationSystem;
        _powerSystem = powerSystem;
        _securitySystem = securitySystem;
        _hazardSystem = hazardSystem;
        _breachSystem = breachSystem;
        _footprintSystem = footprintSystem;
        _grimeSystem = grimeSystem;
        _doorSystem = doorSystem;
        _wallMountSystem = wallMountSystem;
        _exitCargoSystem = exitCargoSystem;
        _nextTick = nextTick;
        RuleUid = ruleUid;
        _themeId = themeId;
        _dungeonConfig = dungeonConfig;
        _extractionPoint = extractionPoint;
        _seed = seed;
        _raidIndex = raidIndex;
    }

    protected override async Task<EntityUid?> Process()
    {
        var theme = _prototypeManager.Index(_themeId);
        var attempts = Math.Max(1, theme.GenerationAttempts);

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var seed = unchecked(_seed + attempt);
            var (mapUid, raidMapComponent, grid) = CreateRaidMap(theme, seed, attempt + 1);

            try
            {
                if (await TryMakeRaid(theme, mapUid, raidMapComponent, grid, seed, lastAttempt: attempt == attempts - 1) is not { } failure)
                    return mapUid;

                _sawmill.Info($"Raid map attempt {attempt + 1} of {attempts} for theme {_themeId} (seed {seed}) was discarded: {failure}");
            }
            catch (OperationCanceledException)
            {
                // Cancelled: the map must not outlive the job.
                DeleteMap(mapUid);
                throw;
            }
            catch (Exception exception)
            {
                // A bug in one map (a dungeon layer, say) costs that attempt, not the raid.
                _sawmill.Error($"Raid map attempt {attempt + 1} of {attempts} for theme {_themeId} (seed {seed}) failed:\n{exception}");
            }

            DeleteMap(mapUid);

            // The next attempt starts on a tick of its own. This also puts the job back in the queue's hands after an
            // exception from the dungeon, which arrives outside the queue's run of the job.
            await WaitAsyncTask(_nextTick());
        }

        _sawmill.Warning($"No usable raid map for theme {_themeId} in {attempts} attempts from seed {_seed}");
        return null;
    }

    // The seed contract: every stage draws from its own stream, System.Random(seed * 31 + salt), so what one stage
    // draws never shifts another's. A salt may never change or repeat, and a new stage takes a new one.
    private const int PopulationSalt = 17;
    private const int PowerSalt = 29;
    private const int SecuritySalt = 41;
    private const int BreachSalt = 53;
    private const int HazardsSalt = 59;
    private const int CorridorLightsSalt = 71;
    private const int GrimeSalt = 97;
    private const int ExitSalt = 101;
    private const int ExitCargoSalt = 103;

    private delegate void KsRaidPlacementStage(
        KsRaidGenerationJob job,
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random);

    private readonly record struct KsRaidStageEntry(string Name, int Salt, KsRaidPlacementStage Run);

    /// <summary>
    ///     The stages between the power plant and the population that only place things, in the order they run.
    /// </summary>
    private static readonly KsRaidStageEntry[] PlacementStages =
    [
        new("corridor lights", CorridorLightsSalt, static (job, raidMap, grid, theme, random) => job._powerSystem.PlaceCorridorLights(raidMap, grid, theme, random)),
        new("security", SecuritySalt, static (job, raidMap, grid, theme, random) => job._securitySystem.Place(raidMap, grid, theme, random)),
        new("hazards", HazardsSalt, static (job, raidMap, grid, theme, random) => job._hazardSystem.Place(raidMap, grid, theme, random)),
        new("exit cargo", ExitCargoSalt, static (job, raidMap, grid, theme, random) => job._exitCargoSystem.Place(raidMap, grid, random)),
        new("grime", GrimeSalt, static (job, raidMap, grid, theme, random) => job._grimeSystem.Scatter(raidMap, grid, theme, random)),
    ];

    private static System.Random StageRandom(int seed, int salt)
    {
        return new System.Random(unchecked(seed * 31 + salt));
    }

    /// <summary>
    ///     Makes the raid on a new map: dungeon, layout, power, security and population. Null on success, else why the
    ///         map was discarded.
    /// </summary>
    private async Task<string?> TryMakeRaid(
        KsRaidThemePrototype theme,
        EntityUid mapUid,
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        int seed,
        bool lastAttempt)
    {
        // The layout's stream starts before the dungeon: which special rooms to ask for may hang on its first draws.
        var layoutRandom = new System.Random(seed);
        if (!_layoutSystem.TryPlanSpecialRooms(theme, layoutRandom, lastAttempt, out var specialRoomPlan, out var failure))
            return failure;

        if (await TryBuildLayout(theme, mapUid, raidMapComponent, grid, seed, layoutRandom, specialRoomPlan) is { } layoutFailure)
            return layoutFailure;

        if (await TryPlaceFacility(theme, mapUid, raidMapComponent, grid, seed) is { } placeFailure)
            return placeFailure;

        await PopulateRaid(theme, mapUid, raidMapComponent, grid, seed);
        return null;
    }

    /// <summary>
    ///     The dungeon and the layout read from it, with the doors the dungeon made recorded. Null on success.
    /// </summary>
    private async Task<string?> TryBuildLayout(
        KsRaidThemePrototype theme,
        EntityUid mapUid,
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        int seed,
        System.Random layoutRandom,
        KsRaidSpecialRoomPlan specialRoomPlan)
    {
        var dungeonConfig = _dungeonConfig(specialRoomPlan.Requests);
        var dungeons = await WaitAsyncTask(_dungeonSystem.GenerateDungeonAsync(dungeonConfig, grid.Owner, grid.Comp, Vector2i.Zero, seed));
        var rooms = dungeons.SelectMany(dungeon => dungeon.Rooms).ToList();
        var core = KsRaidLayoutSystem.FlattenCore(dungeons);
        var sectors = KsRaidLayoutSystem.FlattenSectors(dungeons);
        var roomRecords = KsRaidLayoutSystem.FlattenRoomRecords(dungeons);

        if (!_layoutSystem.TryBuildLayout(
                (mapUid, raidMapComponent),
                grid,
                rooms,
                theme,
                layoutRandom,
                out var failure,
                core: core,
                sectors: sectors,
                roomRecords: roomRecords,
                specialRoomPlan: specialRoomPlan))
        {
            return failure;
        }

        raidMapComponent.DoorTiles.Clear();
        foreach (var dungeon in dungeons)
        {
            raidMapComponent.DoorTiles.UnionWith(dungeon.Entrances);
            raidMapComponent.DoorTiles.UnionWith(dungeon.KsDoorTiles);
        }

        return null;
    }

    /// <summary>
    ///     Everything placed on the built layout, up to the tile lock: breaches, wall mounts, doors, exits, power and the
    ///         placement stages. Null on success, else why the map was discarded.
    /// </summary>
    private async Task<string?> TryPlaceFacility(
        KsRaidThemePrototype theme,
        EntityUid mapUid,
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        int seed)
    {
        // Carving a breach must never split the grid either, so this is no longer after the lock; own stream.
        grid.Comp.CanSplit = false;
        _breachSystem.Carve((mapUid, raidMapComponent), grid, theme, StageRandom(seed, BreachSalt));
        await SuspendIfOutOfTime();

        // what the dungeon hung on the walls, whatever hung it, faces somewhere it can be used from; draws nothing
        var (turnedMounts, removedMounts) = _wallMountSystem.FaceOpenSides(grid);
        _sawmill.Info($"Raid map for theme {_themeId} (seed {_seed}): {turnedMounts} wall mounts turned, {removedMounts} with no usable side removed");

        // the airlocks take the look of their area, before the power sees the final doors; draws nothing
        _doorSystem.Restyle((mapUid, raidMapComponent), grid, theme);

        // Which kind stands on each extraction tile: own stream, so a theme's mix moves nothing else.
        SpawnExtractionPoints(raidMapComponent, grid, theme, StageRandom(seed, ExitSalt));
        await SuspendIfOutOfTime();

        // Before the population, which then keeps off the plant's tiles; own stream as well.
        if (!_powerSystem.TryPower((mapUid, raidMapComponent), grid, theme, StageRandom(seed, PowerSalt), out var failure))
            return failure;

        // The stages that place something and nothing else, each on a stream of its own: dim wall lights along the
        // corridors (as bus loads of their own); the security fixtures, after the plant, which they keep clear of, and
        // before the population, which keeps clear of them; the hazards, after the fixtures and before the population;
        // the crate pads' cargo, clear of all of those and before the raid opens, so it is stamped as loot; the grime,
        // last, over the floor as everything before left it.
        foreach (var stage in PlacementStages)
        {
            stage.Run(this, (mapUid, raidMapComponent), grid, theme, StageRandom(seed, stage.Salt));
            await SuspendIfOutOfTime();
        }

        // What comes with the placed things (the tile under a gate, the decal under a turret): a tile change, so it
        // must come before the lock. Draws nothing, so it has no stream.
        _footprintSystem.Apply(grid);

        // From here on no tile of the facility changes, so it never splits into pieces: nothing breaks through to the
        // void but walls. After every stage that sets tiles (the locked grid undoes them); nothing between the breaches
        // and here changes one otherwise.
        _protectedGridSystem.SetTilesLocked(grid.Owner, true);

        return null;
    }

    /// <summary>
    ///     Fills the locked raid with its NPCs and items, a few spawns a tick.
    /// </summary>
    private async Task PopulateRaid(
        KsRaidThemePrototype theme,
        EntityUid mapUid,
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        int seed)
    {
        // Own stream: the layout's draws do not shift what the population gets. A few spawns a tick: the map is
        // paused and stays so until the job is done, so nothing sees it half filled.
        var npcs = 0;
        var items = 0;
        var spawnsThisTick = 0;
        foreach (var spawn in _populationSystem.Populate((mapUid, raidMapComponent), grid, theme, StageRandom(seed, PopulationSalt)))
        {
            switch (spawn.Kind)
            {
                case KsRaidSpawnKind.Npc:
                    npcs++;
                    break;
                case KsRaidSpawnKind.Item:
                    items++;
                    break;
            }

            if (++spawnsThisTick < PopulationSpawnsPerTick && StopWatch.Elapsed.TotalSeconds <= MaxTime)
                continue;

            // The queue would run the job again this tick while it has time left: wait for the next one.
            await WaitAsyncTask(_nextTick());
            spawnsThisTick = 0;
        }

        _sawmill.Info($"Raid map for theme {_themeId} (seed {seed}) populated with {npcs} NPCs and {items} items in {raidMapComponent.Rooms.Count} rooms");
    }

    private (EntityUid MapUid, KsRaidMapComponent RaidMapComponent, Entity<MapGridComponent> Grid) CreateRaidMap(KsRaidThemePrototype theme, int seed, int attempt)
    {
        var mapUid = _mapSystem.CreateMap(out var mapId, runMapInit: false);

        // Server culture: the names are for admins.
        _metaDataSystem.SetEntityName(mapUid, _localizationManager.GetString(MapName));

        // The map's own air, read by every tile of the facility (which never has an atmosphere of its own, see
        // KsUsesMapAirComponent) and by the void alike: breathable rooms with no atmosphere simulation to run. The
        // void is no vacuum; decoherence is its harm.
        var moles = new float[Atmospherics.AdjustedNumberOfGases];
        moles[(int) Gas.Oxygen] = Atmospherics.OxygenMolesStandard;
        moles[(int) Gas.Nitrogen] = Atmospherics.NitrogenMolesStandard;
        _atmosphereSystem.SetMapAtmosphere(mapUid, space: false, new GasMixture(moles, theme.Temperature));

        var mapLightComponent = _entityManager.EnsureComponent<MapLightComponent>(mapUid);
        mapLightComponent.AmbientLightColor = theme.AmbientLight;
        _entityManager.Dirty(mapUid, mapLightComponent);

        var parallaxComponent = _entityManager.EnsureComponent<ParallaxComponent>(mapUid);
        parallaxComponent.Parallax = theme.Parallax;
        _entityManager.Dirty(mapUid, parallaxComponent);

        // Gravity on the facility only: off it, in the void, everything floats.
        var grid = _mapSystem.CreateGridEntity(mapUid);
        _metaDataSystem.SetEntityName(grid.Owner, _localizationManager.GetString(GridName));

        _entityManager.EnsureComponent<KsRaidFacilityComponent>(grid.Owner);
        _entityManager.EnsureComponent<KsUsesMapAirComponent>(grid.Owner);

        // The roof over every tile of the facility, which shuts the map's ambient light out of all of it: what is left
        // inside is this, and what the lamps add.
        var implicitRoofComponent = _entityManager.EnsureComponent<ImplicitRoofComponent>(grid.Owner);
        implicitRoofComponent.Color = theme.RoofLight;
        _entityManager.Dirty(grid.Owner, implicitRoofComponent);

        var gravityComponent = _entityManager.EnsureComponent<GravityComponent>(grid.Owner);
        gravityComponent.Enabled = true;
        gravityComponent.Inherent = true;
        _entityManager.Dirty(grid.Owner, gravityComponent);

        // Pinned: a static body, which nothing pushes, turns or flies.
        if (_entityManager.TryGetComponent<ShuttleComponent>(grid.Owner, out var shuttleComponent))
            shuttleComponent.Enabled = false;
        _shuttleSystem.Disable(grid.Owner);

        var raidMapComponent = _entityManager.EnsureComponent<KsRaidMapComponent>(mapUid);
        raidMapComponent.GridUid = grid.Owner;
        raidMapComponent.RuleUid = RuleUid;
        raidMapComponent.RaidIndex = _raidIndex;
        raidMapComponent.Theme = _themeId;
        raidMapComponent.Seed = seed;
        raidMapComponent.Attempts = attempt;

        // Initialised so what the dungeon spawns gets its MapInit; paused until the rule opens the raid.
        _mapSystem.InitializeMap(mapId);
        _mapSystem.SetPaused(mapUid, true);

        return (mapUid, raidMapComponent, grid);
    }

    /// <summary>
    ///     An extraction point on each extraction tile: the rule's plain one, or a conditional kind of the theme's mix.
    /// </summary>
    private void SpawnExtractionPoints(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid, KsRaidThemePrototype theme, System.Random random)
    {
        if (_extractionPoint is not { } extractionPoint)
            return;

        var tiles = raidMapComponent.ExtractionTiles;
        var prototypes = KsRaidExitMixer.Assign(theme.Exits, tiles.Count, extractionPoint, random);
        for (var index = 0; index < tiles.Count; index++)
        {
            var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tiles[index]);
            raidMapComponent.ExtractionPoints.Add(_entityManager.SpawnAtPosition(prototypes[index], coordinates));
        }
    }

    private void DeleteMap(EntityUid mapUid)
    {
        if (!_entityManager.Deleted(mapUid))
            _entityManager.DeleteEntity(mapUid);
    }
}
