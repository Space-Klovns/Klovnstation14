using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Extraction.Population;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Content.Shared.Parallax;
using Robust.Server.GameObjects;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Makes one raid map: a paused map-grid with the theme's air, light, gravity and parallax, the theme's dungeon
///         generated on it, its layout worked out, and its rooms populated. A map whose layout fails is deleted and generated again from
///         the next seed, up to the theme's number of attempts; the result is null if none worked.
/// </summary>
/// <remarks>
///     The map is deleted here, not left to the caller, on every way out but success, cancellation included: a
///         cancelled job still waits for the dungeon it started (that job cannot be cancelled from here, and deleting
///         its grid under it would break it), then deletes the map once it is next run.
/// </remarks>
public sealed class KsRaidGenerationJob : Job<EntityUid?>
{
    private readonly IEntityManager _entityManager;
    private readonly IPrototypeManager _prototypeManager;
    private readonly ILocalizationManager _localizationManager;
    private readonly ISawmill _sawmill;
    private readonly SharedMapSystem _mapSystem;
    private readonly MetaDataSystem _metaDataSystem;
    private readonly AtmosphereSystem _atmosphereSystem;
    private readonly DungeonSystem _dungeonSystem;
    private readonly KsRaidLayoutSystem _layoutSystem;
    private readonly KsRaidPopulationSystem _populationSystem;

    public readonly EntityUid RuleUid;
    private readonly ProtoId<KsRaidThemePrototype> _themeId;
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
        KsRaidLayoutSystem layoutSystem,
        KsRaidPopulationSystem populationSystem,
        EntityUid ruleUid,
        ProtoId<KsRaidThemePrototype> themeId,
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
        _layoutSystem = layoutSystem;
        _populationSystem = populationSystem;
        RuleUid = ruleUid;
        _themeId = themeId;
        _extractionPoint = extractionPoint;
        _seed = seed;
        _raidIndex = raidIndex;
    }

    protected override async Task<EntityUid?> Process()
    {
        var theme = _prototypeManager.Index(_themeId);
        var config = _prototypeManager.Index(theme.Dungeon);
        var attempts = Math.Max(1, theme.GenerationAttempts);

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var seed = unchecked(_seed + attempt);
            var (mapUid, grid, raidMap) = CreateRaidMap(theme, seed, attempt + 1);

            try
            {
                var dungeons = await WaitAsyncTask(_dungeonSystem.GenerateDungeonAsync(config, mapUid, grid, Vector2i.Zero, seed));
                var rooms = dungeons.SelectMany(dungeon => dungeon.Rooms).ToList();

                if (_layoutSystem.TryBuildLayout((mapUid, grid, raidMap), rooms, theme, new System.Random(seed), out var failure))
                {
                    SpawnExtractionPoints((mapUid, grid, raidMap));

                    // Own stream: the layout's draws do not shift what the population gets.
                    var population = _populationSystem.Populate((mapUid, grid, raidMap), theme, new System.Random(unchecked(seed * 31 + 17)));
                    _sawmill.Info($"Raid map for theme {_themeId} (seed {seed}) populated with {population.Npcs} NPCs and {population.Items} items in {raidMap.Rooms.Count} rooms");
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

    private (EntityUid MapUid, MapGridComponent Grid, KsRaidMapComponent RaidMap) CreateRaidMap(KsRaidThemePrototype theme, int seed, int attempt)
    {
        var mapUid = _mapSystem.CreateMap(out var mapId, runMapInit: false);
        var grid = _entityManager.EnsureComponent<MapGridComponent>(mapUid);

        // Server culture: the name is for admins.
        _metaDataSystem.SetEntityName(mapUid, _localizationManager.GetString("ks-extraction-raid-map-name"));

        var gravity = _entityManager.EnsureComponent<GravityComponent>(mapUid);
        gravity.Enabled = true;
        _entityManager.Dirty(mapUid, gravity);

        var moles = new float[Atmospherics.AdjustedNumberOfGases];
        moles[(int) Gas.Oxygen] = Atmospherics.OxygenMolesStandard;
        moles[(int) Gas.Nitrogen] = Atmospherics.NitrogenMolesStandard;
        _atmosphereSystem.SetMapAtmosphere(mapUid, space: false, new GasMixture(moles, theme.Temperature));

        var light = _entityManager.EnsureComponent<MapLightComponent>(mapUid);
        light.AmbientLightColor = theme.AmbientLight;
        _entityManager.Dirty(mapUid, light);

        var parallax = _entityManager.EnsureComponent<ParallaxComponent>(mapUid);
        parallax.Parallax = theme.Parallax;
        _entityManager.Dirty(mapUid, parallax);

        var raidMap = _entityManager.EnsureComponent<KsRaidMapComponent>(mapUid);
        raidMap.RuleUid = RuleUid;
        raidMap.RaidIndex = _raidIndex;
        raidMap.Theme = _themeId;
        raidMap.Seed = seed;
        raidMap.Attempts = attempt;

        // Initialised so what the dungeon spawns gets its MapInit; paused until the rule opens the raid.
        _mapSystem.InitializeMap(mapId);
        _mapSystem.SetPaused(mapUid, true);

        return (mapUid, grid, raidMap);
    }

    private void SpawnExtractionPoints(Entity<MapGridComponent, KsRaidMapComponent> raidMap)
    {
        if (_extractionPoint is not { } extractionPoint)
            return;

        foreach (var tile in raidMap.Comp2.ExtractionTiles)
        {
            var coordinates = _mapSystem.GridTileToLocal(raidMap.Owner, raidMap.Comp1, tile);
            raidMap.Comp2.ExtractionPoints.Add(_entityManager.SpawnAtPosition(extractionPoint, coordinates));
        }
    }

    private void DeleteMap(EntityUid mapUid)
    {
        if (!_entityManager.Deleted(mapUid))
            _entityManager.DeleteEntity(mapUid);
    }
}
