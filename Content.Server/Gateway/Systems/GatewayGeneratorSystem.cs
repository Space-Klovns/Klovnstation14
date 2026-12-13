using System.Linq;
using Content.Server.Gateway.Components;
using Content.Server.Parallax;
using Content.Server.Procedural;
using Content.Shared.CCVar;
using Content.Shared.Dataset;
using Content.Shared.Maps;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Procedural;
using Content.Shared.Salvage;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.Gateway.Systems;

/// <summary>
/// Generates gateway destinations regularly and indefinitely that can be chosen from.
/// </summary>
public sealed partial class GatewayGeneratorSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfgManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ITileDefinitionManager _tileDefManager = default!;
    /* [Dependency] private BiomeSystem _biome = default!; */ // KS14: replaced by the generated planet below
    [Dependency] private Content.Server._KS14.Planet.KsPlanetSystem _ksPlanet = default!; // KS14: added
    [Dependency] private DungeonSystem _dungeon = default!;
    [Dependency] private GatewaySystem _gateway = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedSalvageSystem _salvage = default!;
    [Dependency] private TileSystem _tile = default!;

    private static readonly ProtoId<LocalizedDatasetPrototype> PlanetNames = "NamesBorer";
    // KS14 Start: a generated planet instead of a biome
    // private static readonly ProtoId<BiomeTemplatePrototype> BiomeTemplate = "Continental";
    private static readonly ProtoId<Content.Shared._KS14.Planet.KsPlanetPrototype> Planet = "GatewayPlainsPlanet";

    /// <summary>
    /// Tiles each way from where the dungeon goes that the planet keeps clear for it, since it is only built once the
    /// gateway opens.
    /// </summary>
    private const int DungeonClearance = 64;
    // KS14 End
    private static readonly ProtoId<DungeonConfigPrototype> DungeonConfig = "Experiment";

    // TODO:
    // Fix shader some more
    // Show these in UI
    // Use regular mobs for thingo.

    // Use salvage mission params
    // Add the funny song
    // Put salvage params in the UI

    // Re-use salvage config stuff for the RNG
    // Have it in the UI like expeditions.

    // Also add weather coz it's funny.

    // Add songs (incl. the downloaded one) to the ambient music playlist for planet probably.
    // Copy most of salvage mission spawner

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GatewayGeneratorComponent, MapInitEvent>(OnGeneratorMapInit);
        SubscribeLocalEvent<GatewayGeneratorComponent, ComponentShutdown>(OnGeneratorShutdown);
        SubscribeLocalEvent<GatewayGeneratorDestinationComponent, AttemptGatewayOpenEvent>(OnGeneratorAttemptOpen);
        SubscribeLocalEvent<GatewayGeneratorDestinationComponent, GatewayOpenEvent>(OnGeneratorOpen);
    }

    private void OnGeneratorShutdown(EntityUid uid, GatewayGeneratorComponent component, ref ComponentShutdown args)
    {
        foreach (var genUid in component.Generated)
        {
            if (Deleted(genUid))
                continue;

            QueueDel(genUid);
        }
    }

    private void OnGeneratorMapInit(EntityUid uid, GatewayGeneratorComponent generator, MapInitEvent args)
    {
        if (!_cfgManager.GetCVar(CCVars.GatewayGeneratorEnabled))
            return;

        generator.NextUnlock = TimeSpan.FromMinutes(5);

        for (var i = 0; i < 3; i++)
        {
            GenerateDestination(uid, generator);
        }
    }

    private void GenerateDestination(EntityUid uid, GatewayGeneratorComponent? generator = null)
    {
        if (!Resolve(uid, ref generator))
            return;

        var tileDef = _tileDefManager["FloorSteel"];
        const int MaxOffset = 256;
        var tiles = new List<(Vector2i Index, Tile Tile)>();
        var seed = _random.Next();
        var random = new Random(seed);
        var mapUid = _maps.CreateMap();

        var gatewayName = _salvage.GetFTLName(ProtoMan.Index(PlanetNames), seed);
        _metadata.SetEntityName(mapUid, gatewayName);

        var origin = new Vector2i(random.Next(-MaxOffset, MaxOffset), random.Next(-MaxOffset, MaxOffset));
        var restricted = new RestrictedRangeComponent
        {
            Origin = origin
        };
        AddComp(mapUid, restricted);

        // KS14 Start: a generated planet, kept clear for the landing pad and the dungeon to come
        // _biome.EnsurePlanet(mapUid, ProtoMan.Index(BiomeTemplate), seed);
        var dungeonPosition = GetDungeonPosition(origin, seed);
        _ksPlanet.MakePlanet(mapUid, Planet, seed, new List<Box2i>
        {
            new(origin - new Vector2i(2, 2), origin + new Vector2i(3, 3)),
            new(dungeonPosition - new Vector2i(DungeonClearance, DungeonClearance), dungeonPosition + new Vector2i(DungeonClearance, DungeonClearance)),
        });
        // KS14 End

        var grid = Comp<MapGridComponent>(mapUid);

        for (var x = -2; x <= 2; x++)
        {
            for (var y = -2; y <= 2; y++)
            {
                tiles.Add((new Vector2i(x, y) + origin, new Tile(tileDef.TileId, variant: _tile.PickVariant((ContentTileDefinition)tileDef, random))));
            }
        }

        // Clear area nearby as a sort of landing pad.
        _maps.SetTiles(mapUid, grid, tiles);

        _metadata.SetEntityName(mapUid, gatewayName);
        var originCoords = new EntityCoordinates(mapUid, origin);

        var genDest = AddComp<GatewayGeneratorDestinationComponent>(mapUid);
        genDest.Origin = origin;
        genDest.Seed = seed;
        genDest.Generator = uid;

        // Create the gateway.
        var gatewayUid = SpawnAtPosition(generator.Proto, originCoords);
        var gatewayComp = Comp<GatewayComponent>(gatewayUid);
        _gateway.SetDestinationName(gatewayUid, FormattedMessage.FromMarkupOrThrow($"[color=#D381C996]{gatewayName}[/color]"), gatewayComp);
        _gateway.SetEnabled(gatewayUid, true, gatewayComp);
        generator.Generated.Add(mapUid);
    }

    // KS14 Start: where the dungeon goes, for the planet to keep clear before it is built
    private Vector2i GetDungeonPosition(Vector2i origin, int seed)
    {
        var random = new Random(seed);
        var dungeonDistance = random.Next(3, 6);
        var dungeonRotation = _dungeon.GetDungeonRotation(seed);
        return (origin + dungeonRotation.RotateVec(new Vector2i(0, dungeonDistance))).Floored();
    }
    // KS14 End

    private void OnGeneratorAttemptOpen(Entity<GatewayGeneratorDestinationComponent> ent, ref AttemptGatewayOpenEvent args)
    {
        if (ent.Comp.Loaded || args.Cancelled)
            return;

        if (!TryComp(ent.Comp.Generator, out GatewayGeneratorComponent? generatorComp))
            return;

        if (generatorComp.NextUnlock + _metadata.GetPauseTime(ent.Owner) <= _timing.CurTime)
            return;

        args.Cancelled = true;
    }

    private void OnGeneratorOpen(Entity<GatewayGeneratorDestinationComponent> ent, ref GatewayOpenEvent args)
    {
        if (ent.Comp.Loaded)
            return;

        if (TryComp(ent.Comp.Generator, out GatewayGeneratorComponent? generatorComp))
        {
            generatorComp.NextUnlock = _timing.CurTime + generatorComp.UnlockCooldown;
            _gateway.UpdateAllGateways();
            // Generate another destination to keep them going.
            GenerateDestination(ent.Comp.Generator);
        }

        if (!TryComp(args.MapUid, out MapGridComponent? grid))
            return;

        ent.Comp.Locked = false;
        ent.Comp.Loaded = true;

        // Do dungeon
        var seed = ent.Comp.Seed;
        var origin = ent.Comp.Origin;
        // KS14 Start: worked out once for the planet too
        // var random = new Random(seed);
        // var dungeonDistance = random.Next(3, 6);
        // var dungeonRotation = _dungeon.GetDungeonRotation(seed);
        // var dungeonPosition = (origin + dungeonRotation.RotateVec(new Vector2i(0, dungeonDistance))).Floored();
        var dungeonPosition = GetDungeonPosition(origin, seed);
        // KS14 End

        _dungeon.GenerateDungeon(ProtoMan.Index(DungeonConfig), args.MapUid, grid, dungeonPosition, seed);

        // TODO: Dungeon mobs + loot.

        // KS14 Start: the planet's own markers; gateway planets have no mobs
        // // Do markers on the map.
        // if (TryComp(ent.Owner, out BiomeComponent? biomeComp) && generatorComp != null)
        // {
        //     // - Loot
        //     var lootLayers = generatorComp.LootLayers.ToList();

        //     for (var i = 0; i < generatorComp.LootLayerCount; i++)
        //     {
        //         var layerIdx = random.Next(lootLayers.Count);
        //         var layer = lootLayers[layerIdx];
        //         lootLayers.RemoveSwap(layerIdx);

        //         _biome.AddMarkerLayer(ent.Owner, biomeComp, layer.Id);
        //     }

        //     // - Mobs
        //     var mobLayers = generatorComp.MobLayers.ToList();

        //     for (var i = 0; i < generatorComp.MobLayerCount; i++)
        //     {
        //         var layerIdx = random.Next(mobLayers.Count);
        //         var layer = mobLayers[layerIdx];
        //         mobLayers.RemoveSwap(layerIdx);

        //         _biome.AddMarkerLayer(ent.Owner, biomeComp, layer.Id);
        //     }
        // }
        // KS14 End
    }
}
