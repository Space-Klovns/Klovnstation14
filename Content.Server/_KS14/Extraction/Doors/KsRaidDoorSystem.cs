using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Doors;

/// <summary>
///     Gives a raid's airlocks the look of the area they are in: each swapped for its zone's
///         <see cref="KsRaidZone.Airlock"/>, the doors of the gate and connector rooms for
///         <see cref="KsRaidThemePrototype.GateAirlock"/>. Draws nothing. Nothing of the generator holds a door's
///         entity (gates and connectors record tiles), so a swap leaves no record behind it; it runs before the
///         power, which then sees the final doors. Only doors on a doorway tile the generator recorded
///         (<see cref="KsRaidMapComponent.DoorTiles"/>) are swapped: doors mapped inside room templates keep their
///         prototype, access and bolts.
/// </summary>
public sealed partial class KsRaidDoorSystem : EntitySystem
{
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;

    public void Restyle(Entity<KsRaidMapComponent> raidMap, Entity<MapGridComponent> grid, KsRaidThemePrototype theme)
    {
        if (theme.GateAirlock == null && !theme.Zones.Exists(zone => zone.Airlock != null))
            return;

        var gateDoorTiles = new HashSet<Vector2i>();
        foreach (var gate in raidMap.Comp.Gates)
        {
            gateDoorTiles.Add(gate.DoorA);
            gateDoorTiles.Add(gate.DoorB);
        }

        foreach (var connector in raidMap.Comp.Connectors)
        {
            gateDoorTiles.Add(connector.OuterDoor);
            gateDoorTiles.Add(connector.InnerDoor);
        }

        var airlocks = _raidTileSystem.GetAirlocks(raidMap.Comp, grid);
        airlocks.Sort((first, second) => KsTileOrder.Compare(first.Tile, second.Tile));
        foreach (var airlock in airlocks)
        {
            // A windoor or vault door mapped inside a room template is not a doorway the generator made.
            if (!raidMap.Comp.DoorTiles.Contains(airlock.Tile) && !gateDoorTiles.Contains(airlock.Tile))
                continue;

            var wanted = gateDoorTiles.Contains(airlock.Tile) && theme.GateAirlock is { } gateAirlock
                ? gateAirlock
                : theme.Zones[airlock.Zone].Airlock;

            if (wanted is { } prototype && MetaData(airlock.Uid).EntityPrototype?.ID != prototype.Id)
                Swap(grid, airlock, prototype);
        }
    }

    private void Swap(Entity<MapGridComponent> grid, KsRaidAirlock airlock, EntProtoId prototype)
    {
        var rotation = Transform(airlock.Uid).LocalRotation;
        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, airlock.Tile);
        Del(airlock.Uid);
        var replacement = SpawnAtPosition(prototype, coordinates);
        Transform(replacement).LocalRotation = rotation;
    }
}
