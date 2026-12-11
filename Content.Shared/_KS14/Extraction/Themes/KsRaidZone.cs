using Content.Shared.EntityTable;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Extraction.Themes.Loot;
using Content.Shared._KS14.Extraction.Themes.Security;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes;

[DataDefinition]
public sealed partial class KsRaidZone
{
    /// <summary>
    ///     Distance zones only: the zone holds the rooms at most this far from the nearest insertion, as a fraction of
    ///         the distance of the farthest room, so zones scale with the map. Where this would leave a zone empty, the
    ///         rooms nearest its edge are moved into it, so none ever is.
    /// </summary>
    [DataField]
    public float MaxDistanceFraction = 1f;

    /// <summary>
    ///     Null: a distance zone (<see cref="MaxDistanceFraction"/>). Set on every zone of a theme or on none; see
    ///         <see cref="KsRaidThemePrototype.Zones"/>.
    /// </summary>
    [DataField]
    public KsRaidRing? Ring;

    /// <summary>
    ///     <see cref="KsRaidRing.Outer"/> only: the relative odds that a sector is this kind.
    /// </summary>
    [DataField]
    public float SectorWeight = 1f;

    /// <summary>
    ///     <see cref="KsRaidRing.Outer"/> only: the most sectors of one raid that are this kind.
    /// </summary>
    [DataField]
    public int MaxSectors = 4;

    /// <summary>
    ///     <see cref="KsRaidRing.Outer"/> only: the fewest sectors of one raid that are this kind, drawn before the
    ///         rest.
    /// </summary>
    [DataField]
    public int MinSectors;

    /// <summary>
    ///     <see cref="KsRaidRing.Outer"/> only: nobody is put in here while any other sector will take them.
    /// </summary>
    [DataField]
    public bool AvoidInsertions;

    [DataField]
    public float NpcBudgetPerRoom;

    [DataField]
    public List<KsRaidNpcEntry> Npcs = new();

    [DataField]
    public ProtoId<EntityTablePrototype>? Loot;

    [DataField]
    public int LootRollsPerRoom;

    /// <summary>
    ///     Part of this zone's loot, and of its hot rooms', goes into containers. Null: all of it lies on the floor.
    /// </summary>
    [DataField]
    public KsRaidLootContainers? LootContainers;

    /// <summary>
    ///     Fed by the raid's power bus (<see cref="KsRaidThemePrototype.Power"/>): its lights go out when the plant is
    ///         sabotaged. Corridors belong to the zone of the nearest room, the core's to the core.
    /// </summary>
    [DataField]
    public bool Powered;

    /// <summary>
    ///     Whether this zone's sector gets a substation strip of its own on a raid with a power grid
    ///         (<see cref="Power.KsRaidPowerSettings.Grid"/>). False: its bus loads follow the core's relay.
    /// </summary>
    [DataField]
    public bool Substation = true;

    /// <summary>
    ///     What powers this zone's airlocks, a door belonging to the zone of the room it opens into. Needs
    ///         <see cref="KsRaidThemePrototype.Power"/>.
    /// </summary>
    [DataField]
    public Power.KsRaidDoorPower DoorPower = Power.KsRaidDoorPower.Unchanged;

    /// <summary>
    ///     What this zone's airlocks are swapped for, a door belonging to the zone of the room it opens into (see
    ///         <see cref="DoorPower"/>); the gate rooms' and connectors' doors take
    ///         <see cref="KsRaidThemePrototype.GateAirlock"/> first. Null: they stay as the dungeon made them.
    /// </summary>
    [DataField]
    public EntProtoId? Airlock;

    /// <summary>
    ///     Light that needs no power, placed on free room tiles like loot but never counted as loot: an unpowered zone's
    ///         only light. Use anchored structures, not items.
    /// </summary>
    [DataField]
    public ProtoId<EntityTablePrototype>? Lights;

    [DataField]
    public int LightRollsPerRoom;

    /// <summary>
    ///     The tables rolled in every room after its NPCs, in this order, which is the order of their draws. A room
    ///         with no free tile left for a spawn gets nothing more, from that table or the ones after it. Null: the
    ///         <see cref="Loot"/> table, then the <see cref="Lights"/> table; when set, those two are not rolled in rooms.
    /// </summary>
    [DataField]
    public List<KsRaidRoomTable>? RoomTables;

    /// <summary>
    ///     Dim wall lights along this zone's corridors (outside the core and every room), one entry per light, spawned
    ///         so the raid's power bus feeds them whatever the zone's <see cref="Powered"/>: they go out with the plant.
    ///         Needs <see cref="KsRaidThemePrototype.Power"/>. Null: the zone's corridors stay dark.
    /// </summary>
    [DataField]
    public ProtoId<EntityTablePrototype>? CorridorLights;

    /// <summary>
    ///     Chebyshev tiles between two of this zone's corridor lights, at least.
    /// </summary>
    [DataField]
    public int CorridorLightSpacing = 8;

    /// <summary>
    ///     Gates in the passages of this zone. Null: none.
    /// </summary>
    [DataField]
    public KsRaidPassageSecurity? PassageSecurity;

    /// <summary>
    ///     Only part of the zone's NPCs stand there at the opening; the rest arrive over the raid, out of sight, to
    ///         keep the population up as contractors kill it. Null: all of them at the opening, none later.
    /// </summary>
    [DataField]
    public KsRaidZoneReinforcement? Reinforcement;

    /// <summary>
    ///     A thin population of another side over the zone's outer-ring rooms, beside its own NPCs. Null: none, and no
    ///         draw is made for it.
    /// </summary>
    [DataField]
    public KsRaidZoneStrays? Strays;

    /// <summary>
    ///     Laser turrets in this zone, per group, worked from <see cref="KsRaidThemePrototype.TurretControl"/>. Null: none.
    /// </summary>
    [DataField]
    public KsRaidZoneTurrets? Turrets;

    /// <summary>
    ///     Tripwire alarms across the passages of this zone, per group. Null: none.
    /// </summary>
    [DataField]
    public KsRaidZoneTripwires? Tripwires;

    /// <summary>
    ///     Rooms soaked in radiation in this zone, per group. Null: none.
    /// </summary>
    [DataField]
    public KsRaidZoneHotRooms? HotRooms;

    /// <summary>
    ///     Compartments breached to the void in this zone, per group. Null: none.
    /// </summary>
    [DataField]
    public KsRaidZoneBreaches? Breaches;

    /// <summary>
    ///     Burn marks and dirt over this zone's floor. Null: none.
    /// </summary>
    [DataField]
    public KsRaidZoneGrime? Grime;

    /// <summary>
    ///     <see cref="RoomTables"/>, or, when unset, the loot table and then the light table, each that is set.
    /// </summary>
    public IReadOnlyList<KsRaidRoomTable> GetRoomTables()
    {
        if (RoomTables != null)
            return RoomTables;

        var tables = new List<KsRaidRoomTable>();
        if (Loot is { } loot)
            tables.Add(new KsRaidRoomTable { Table = loot, Rolls = LootRollsPerRoom, Kind = KsRaidRoomTableKind.Item });

        if (Lights is { } lights)
            tables.Add(new KsRaidRoomTable { Table = lights, Rolls = LightRollsPerRoom, Kind = KsRaidRoomTableKind.Light });

        return tables;
    }
}
