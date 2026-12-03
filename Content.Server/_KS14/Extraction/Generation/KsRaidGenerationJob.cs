using System.Threading;
using System.Threading.Tasks;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Extraction;
using Content.Shared.Atmos;
using Content.Shared.Gravity;
using Robust.Server.GameObjects;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Makes one raid map: paused, with its air, light and gravity, and returns it for the rule to start.
/// </summary>
/// <remarks>
///     STUB for milestone M1: the map is a 9 by 9 floor with one insertion point in its middle. M2 replaces
///         <see cref="Process"/> with the dungeon, the layout and its retries; the constructor and the way the map
///         is set up stay.
/// </remarks>
public sealed class KsRaidGenerationJob : Job<EntityUid?>
{
    private const int StubSize = 9;

    private readonly IEntityManager _entityManager;
    private readonly IPrototypeManager _prototypeManager;
    private readonly ILocalizationManager _localizationManager;
    private readonly SharedMapSystem _mapSystem;
    private readonly MetaDataSystem _metaDataSystem;
    private readonly AtmosphereSystem _atmosphereSystem;
    private readonly ITileDefinitionManager _tileDefinitionManager;

    public readonly EntityUid RuleUid;
    private readonly ProtoId<KsRaidThemePrototype> _themeId;
    private readonly int _seed;
    private readonly int _raidIndex;

    public KsRaidGenerationJob(
        double maxTime,
        IEntityManager entityManager,
        IPrototypeManager prototypeManager,
        ILocalizationManager localizationManager,
        SharedMapSystem mapSystem,
        MetaDataSystem metaDataSystem,
        AtmosphereSystem atmosphereSystem,
        ITileDefinitionManager tileDefinitionManager,
        EntityUid ruleUid,
        ProtoId<KsRaidThemePrototype> themeId,
        int seed,
        int raidIndex,
        CancellationToken cancellation) : base(maxTime, cancellation)
    {
        _entityManager = entityManager;
        _prototypeManager = prototypeManager;
        _localizationManager = localizationManager;
        _mapSystem = mapSystem;
        _metaDataSystem = metaDataSystem;
        _atmosphereSystem = atmosphereSystem;
        _tileDefinitionManager = tileDefinitionManager;
        RuleUid = ruleUid;
        _themeId = themeId;
        _seed = seed;
        _raidIndex = raidIndex;
    }

    protected override async Task<EntityUid?> Process()
    {
        var theme = _prototypeManager.Index(_themeId);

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

        var raidMap = _entityManager.EnsureComponent<KsRaidMapComponent>(mapUid);
        raidMap.RuleUid = RuleUid;
        raidMap.RaidIndex = _raidIndex;
        raidMap.Theme = _themeId;
        raidMap.Seed = _seed;
        raidMap.Attempts = 1;

        _mapSystem.InitializeMap(mapId);
        _mapSystem.SetPaused(mapUid, true);

        // STUB (M2 replaces it with the dungeon): a square of the first real tile there is.
        var floor = new Tile(FindStubFloorTileId());
        for (var x = 0; x < StubSize; x++)
        {
            for (var y = 0; y < StubSize; y++)
            {
                _mapSystem.SetTile((mapUid, grid), new Vector2i(x, y), floor);
            }
        }

        raidMap.InsertionTiles.Add(new Vector2i(StubSize / 2, StubSize / 2));

        await SuspendIfOutOfTime();
        return mapUid;
    }

    private int FindStubFloorTileId()
    {
        foreach (var definition in _tileDefinitionManager)
        {
            if (definition.TileId != 0)
                return definition.TileId;
        }

        throw new InvalidOperationException("No tile prototype to build the stub raid map from.");
    }
}
