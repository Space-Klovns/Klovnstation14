using Content.Server.Antag;
using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Nuke;
using Content.Shared.Paper;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Station;
using Content.Shared.Station.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.Planet;

/// <summary>
///     Puts the antags of a shuttle-borne rule down on foot when the station is on a planet. Done at the rule's startup,
///         before <see cref="LoadMapRuleSystem"/> would load the shuttle, so none is ever made.
/// </summary>
public sealed partial class KsPlanetRuleOverrideSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private KsPlanetSystem _planets = default!;
    [Dependency] private PaperSystem _paper = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedStationSystem _station = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KsPlanetRuleOverrideComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<KsPlanetRuleOverrideComponent, AntagSelectLocationEvent>(OnSelectLocation);
        SubscribeLocalEvent<KsPlanetRuleOverrideComponent, AfterAntagEntitySelectedEvent>(OnAntagSelected);
    }

    private void OnStartup(Entity<KsPlanetRuleOverrideComponent> rule, ref ComponentStartup args)
    {
        if (!TryFindPlanetStation(out var station, out var planet, out var stationBounds))
            return;

        var tile = default(Vector2i);
        var random = new System.Random(_random.Next());

        if (!_planets.TryFindOpenTile(planet, stationBounds, rule.Comp.MinDistance, rule.Comp.MaxDistance, random, out tile))
        {
            Log.Warning($"{ToPrettyString(rule)} found no open ground near the station; it keeps its shuttle");
            return;
        }

        rule.Comp.Spot = new MapCoordinates(tile + new System.Numerics.Vector2(0.5f, 0.5f), Transform(planet).MapID);
        rule.Comp.Station = station;
        RemComp<LoadMapRuleComponent>(rule);
        RemComp<RuleGridsComponent>(rule);
    }

    /// <summary>
    ///     The first station on a planet, and the world box of its largest grid.
    /// </summary>
    private bool TryFindPlanetStation(out EntityUid station, out EntityUid planet, out Box2 bounds)
    {
        var stations = EntityQueryEnumerator<StationDataComponent>();

        while (stations.MoveNext(out station, out var data))
        {
            if (_station.GetLargestGrid((station, data)) is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp) ||
                Transform(grid).MapUid is not { } map ||
                !HasComp<KsPlanetDataComponent>(map))
            {
                continue;
            }

            planet = map;
            bounds = _transform.GetWorldMatrix(grid).TransformBox(gridComp.LocalAABB);
            return true;
        }

        station = default;
        planet = default;
        bounds = default;
        return false;
    }

    private void OnSelectLocation(Entity<KsPlanetRuleOverrideComponent> rule, ref AntagSelectLocationEvent args)
    {
        if (rule.Comp.Spot is { } spot)
            args.Coordinates.Add(spot);
    }

    private void OnAntagSelected(Entity<KsPlanetRuleOverrideComponent> rule, ref AfterAntagEntitySelectedEvent args)
    {
        if (rule.Comp.Spot == null)
            return;

        var antag = args.EntityUid;
        var coordinates = Transform(antag).Coordinates;
        _inventory.TryGetSlotEntity(antag, "back", out var bag);

        foreach (var proto in rule.Comp.ExtraItems)
        {
            var item = Spawn(proto, coordinates);

            // Off the station, a code paper can't tell whose codes it carries.
            if (rule.Comp.Station is { } station && HasComp<NukeCodePaperComponent>(item))
                WriteStationCode(item, station);

            if (bag is { } back && _storage.Insert(back, item, out _, playSound: false))
                continue;

            _hands.PickupOrDrop(antag, item, animate: false);
        }
    }

    /// <summary>
    ///     Writes the code of the station's nuke on a paper, as a nuke code paper on the station would have it.
    /// </summary>
    private void WriteStationCode(EntityUid paper, EntityUid station)
    {
        var grids = CompOrNull<StationDataComponent>(station)?.Grids;
        var nukes = EntityQueryEnumerator<NukeComponent>();

        while (nukes.MoveNext(out var nukeUid, out var nuke))
        {
            var onStation = nuke.OriginStation == station ||
                            nuke.OriginMapGrid is { } origin && origin.Item2 is { } grid && grids?.Contains(grid) == true;

            if (!onStation)
                continue;

            var message = Loc.GetString("nuke-codes-message") + Environment.NewLine +
                          Loc.GetString("nuke-codes-list", ("name", MetaData(nukeUid).EntityName), ("code", nuke.Code));
            _paper.SetContent(paper, message);
            return;
        }
    }
}
