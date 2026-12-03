using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Security;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Procedural;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._KS14.Extraction;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Parallax;
using Content.Shared.Procedural;
using Content.Shared.Tiles;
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
///         its grid under it would break it), then deletes the map once it is next run.
/// </remarks>
public sealed class KsRaidGenerationJob : Job<EntityUid?>
{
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

    public readonly EntityUid RuleUid;
    private readonly ProtoId<KsRaidThemePrototype> _themeId;
    private readonly DungeonConfig _dungeonConfig;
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
        EntityUid ruleUid,
        ProtoId<KsRaidThemePrototype> themeId,
        DungeonConfig dungeonConfig,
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
                var dungeons = await WaitAsyncTask(_dungeonSystem.GenerateDungeonAsync(_dungeonConfig, grid.Owner, grid.Comp, Vector2i.Zero, seed));
                var rooms = dungeons.SelectMany(dungeon => dungeon.Rooms).ToList();
                var core = KsRaidLayoutSystem.FlattenCore(dungeons);

                if (_layoutSystem.TryBuildLayout((mapUid, raidMapComponent), grid, rooms, theme, new System.Random(seed), out var failure, core: core))
                {
                    // From here on no tile of the facility changes, so it never splits into pieces: nothing breaks
                    // through to the void but walls.
                    _protectedGridSystem.SetTilesLocked(grid.Owner, true);
                    grid.Comp.CanSplit = false;

                    SpawnExtractionPoints(raidMapComponent, grid);

                    // Before the population, which then keeps off the plant's tiles; own stream as well.
                    if (!_powerSystem.TryPower((mapUid, raidMapComponent), grid, theme, new System.Random(unchecked(seed * 31 + 29)), out failure))
                    {
                        _sawmill.Info($"Raid map attempt {attempt + 1} of {attempts} for theme {_themeId} (seed {seed}) was discarded: {failure}");
                        DeleteMap(mapUid);
                        await SuspendIfOutOfTime();
                        continue;
                    }

                    // After the plant, which the fixtures keep clear of, and before the population, which keeps clear of
                    // them; own stream.
                    _securitySystem.Place((mapUid, raidMapComponent), grid, theme, new System.Random(unchecked(seed * 31 + 41)));

                    // Own stream: the layout's draws do not shift what the population gets.
                    var population = _populationSystem.Populate((mapUid, raidMapComponent), grid, theme, new System.Random(unchecked(seed * 31 + 17)));
                    _sawmill.Info($"Raid map for theme {_themeId} (seed {seed}) populated with {population.Npcs} NPCs and {population.Items} items in {raidMapComponent.Rooms.Count} rooms");
                    return mapUid;
                }

                _sawmill.Info($"Raid map attempt {attempt + 1} of {attempts} for theme {_themeId} (seed {seed}) was discarded: {failure}");
            }
            catch
            {
                // Cancelled, or the dungeon failed: the map must not outlive the job.
                DeleteMap(mapUid);
                throw;
            }

            DeleteMap(mapUid);
            await SuspendIfOutOfTime();
        }

        _sawmill.Warning($"No usable raid map for theme {_themeId} in {attempts} attempts from seed {_seed}");
        return null;
    }

    private (EntityUid MapUid, KsRaidMapComponent RaidMapComponent, Entity<MapGridComponent> Grid) CreateRaidMap(KsRaidThemePrototype theme, int seed, int attempt)
    {
        var mapUid = _mapSystem.CreateMap(out var mapId, runMapInit: false);

        // Server culture: the names are for admins.
        _metaDataSystem.SetEntityName(mapUid, _localizationManager.GetString(MapName));

        // The map's own air, read by every tile of the facility (which never has an atmosphere of its own, see
        // KsRaidFacilityComponent) and by the void alike: breathable rooms with no atmosphere simulation to run. The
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

    private void SpawnExtractionPoints(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        if (_extractionPoint is not { } extractionPoint)
            return;

        foreach (var tile in raidMapComponent.ExtractionTiles)
        {
            var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
            raidMapComponent.ExtractionPoints.Add(_entityManager.SpawnAtPosition(extractionPoint, coordinates));
        }
    }

    private void DeleteMap(EntityUid mapUid)
    {
        if (!_entityManager.Deleted(mapUid))
            _entityManager.DeleteEntity(mapUid);
    }
}
