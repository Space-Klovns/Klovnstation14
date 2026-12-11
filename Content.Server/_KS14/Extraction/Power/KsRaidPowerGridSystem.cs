using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Signs;
using Content.Server._KS14.Power.Bus;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Power;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     The district power grid of a raid (<see cref="KsRaidPowerGridSettings"/>): the facility is cut into districts (the
///         core, the belt, each sector), and each gets a strip of real machines in one of its rooms, a substation, an area
///         power receiver and a bus relay, fed by a high-voltage trunk from the plant's generator. Every bus load follows
///         the relay of the district its tile is in, so the machines of a strip, or the cable between, are where a
///         district's power is sabotaged. The core's strip stands beside the generator, and its relay is the plain bus.
/// </summary>
/// <remarks>
///     Called by <see cref="KsRaidPowerSystem.TryPower"/> while the raid map is made. The district of a tile is in
///         <c>.Districts.cs</c>, the strips in <c>.Strips.cs</c>, the trunk in <c>.Trunk.cs</c>. Draws only from the stream it
///         is given, and only to pick the strips' spots.
/// </remarks>
public sealed partial class KsRaidPowerGridSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsPowerBusSystem _powerBusSystem = default!;
    [Dependency] private KsRaidWallSignSystem _wallSignSystem = default!;
    [Dependency] private EntityQuery<KsRaidPowerGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<CableComponent> _cableQuery = default!;
    [Dependency] private EntityQuery<KsPowerBusSourceComponent> _sourceQuery = default!;

    /// <summary>
    ///         Whether the bus of <paramref name="district"/> is live. A district with no strip follows the core's.
    /// </summary>
    public bool IsDistrictPowered(EntityUid raidMapUid, int district)
    {
        return _powerBusSystem.IsLive(raidMapUid, GetChannel(raidMapUid, district));
    }

    /// <summary>
    ///     The bus channel the loads of <paramref name="district"/> follow: its strip's, or the core's (0) where it has none.
    /// </summary>
    public int GetChannel(EntityUid raidMapUid, int district)
    {
        return _gridQuery.TryComp(raidMapUid, out var gridComponent) && gridComponent.Strips.TryGetValue(district, out var strip)
            ? strip.Channel
            : KsRaidDistricts.GetChannel(KsRaidDistricts.Core);
    }

    /// <summary>
    ///     The district a tile's low-voltage cable belongs to (<see cref="KsRaidPowerGridComponent.LowVoltageDistrictOfTile"/>): no network spans two. A district with no strip has no source
    ///         for its cable, which stays dead (its bus loads follow the core's relay, but a cable is not carried across
    ///         the districts between).
    /// </summary>
    public int GetLowVoltageDistrict(KsRaidPowerGridComponent gridComponent, Vector2i tile)
    {
        return gridComponent.LowVoltageDistrictOfTile.GetValueOrDefault(tile, KsRaidDistricts.Core);
    }

    /// <summary>
    ///     A load joining the bus on a raid map with a grid follows the relay of its tile's district.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetLoadChannel(ref KsPowerBusGetLoadChannelEvent args)
    {
        if (!_gridQuery.TryComp(args.MapUid, out var gridComponent)
            || Transform(args.Load) is not { GridUid: { } gridUid } transformComponent
            || !TryComp<MapGridComponent>(gridUid, out var mapGridComponent))
        {
            return;
        }

        var tile = _mapSystem.TileIndicesFor(gridUid, mapGridComponent, transformComponent.Coordinates);
        if (gridComponent.DistrictOfTile.TryGetValue(tile, out var district) && gridComponent.Strips.TryGetValue(district, out var strip))
            args.Channel = strip.Channel;
    }

    /// <summary>
    ///     Builds the grid on a raid map whose plant is placed (<see cref="KsRaidPowerComponent"/>): the districts, a
    ///         strip for each, the trunk, and the bus channels. <paramref name="coreSpot"/> is the generator's tile and
    ///         then the three of the core's strip, in a room of index <paramref name="coreRoom"/>. Every tile it takes
    ///         is added to <paramref name="reserved"/>. False, with the reason, if a district has no room a strip fits in
    ///         or the trunk cannot reach one.
    /// </summary>
    public bool TryBuild(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidPowerSettings power,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        int coreRoom,
        Vector2i[] coreSpot,
        System.Random random,
        [NotNullWhen(false)] out string? failure)
    {
        failure = null;
        var settings = power.Grid!;
        var gridComponent = EnsureComp<KsRaidPowerGridComponent>(raidMap.Owner);
        var roomDistricts = GetRoomDistricts(raidMap.Comp, settings);
        gridComponent.DistrictOfTile = GetTileDistricts(raidMap.Comp, roomDistricts, tiles);
        gridComponent.RemoteSwitchWindow = settings.RemoteSwitchWindow;

        reserved.UnionWith(coreSpot);
        var strips = new List<KsRaidStrip> { MakeStrip(raidMap.Comp, tiles, KsRaidDistricts.Core, coreRoom, coreSpot[1..]) };
        foreach (var district in GetStripDistricts(raidMap.Comp, theme, roomDistricts))
        {
            if (!TryPickStrip(raidMap.Comp, tiles, reserved, roomDistricts, district, power.JoinNetwork, settings.PowerRoom, random, out var strip))
            {
                failure = $"no room of the {KsRaidDistricts.GetName(district)} district has space for its substation strip";
                return false;
            }

            reserved.UnionWith(strip.Tiles);
            strips.Add(strip);
        }

        foreach (var strip in strips.Skip(1))
        {
            strip.LeadTile = PickLeadTile(raidMap.Comp, tiles, reserved, strip);
            if (strip.LeadTile is { } pickedLead)
                reserved.Add(pickedLead);
        }

        if (!TryLayTrunk(grid, settings, tiles, coreSpot, strips, gridComponent, out failure))
            return false;

        foreach (var strip in strips)
        {
            SpawnStrip(grid, power, settings, strip, gridComponent);
            gridComponent.Strips[strip.District] = strip;
            gridComponent.ReservedTiles.UnionWith(strip.Tiles);
            if (strip.LeadTile is { } leadTile)
                gridComponent.ReservedTiles.Add(leadTile);
        }

        PlaceRoomSigns(raidMap, grid, settings, tiles, strips);

        // Everything already on the bus is on the plain channel until it is asked again.
        _powerBusSystem.RejoinLoads(raidMap.Owner);
        return true;
    }
}
