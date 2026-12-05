using Content.Shared.Atmos;
using Content.Shared.Damage;
using Content.Shared.EntityTable;
using Content.Shared.Procedural;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction;

/// <summary>
///     What one raid is made of: the dungeon it is generated from, how it is lit and aired, where players are put in
///         and taken out, and what stands in each zone by distance from the insertion points. A kind of its own so
///         the client knows it, as every prototype kind must exist on both sides.
/// </summary>
[Prototype]
public sealed partial class KsRaidThemePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public ProtoId<DungeonConfigPrototype> Dungeon;

    /// <summary>
    ///     Room pack presets to build this raid from, in place of those its <see cref="Dungeon"/> config's
    ///         <c>PrefabDunGen</c> lists; how big the raid is. Null: the config's own.
    /// </summary>
    [DataField]
    public List<ProtoId<DungeonPresetPrototype>>? Presets;

    /// <summary>
    ///     A raid map without a structural core (<c>KsCoreDunGen</c>), or whose core cannot be walked into through a
    ///         connector room, is generated again.
    /// </summary>
    [DataField]
    public bool RequireCore;

    /// <summary>
    ///     Whether extraction points may stand in the core and its connector rooms. Off, whatever is taken from the
    ///         core has to be carried back out.
    /// </summary>
    [DataField]
    public bool AllowCoreExtraction;

    [DataField]
    public Color AmbientLight = Color.FromHex("#4a4f63");

    /// <summary>
    ///     The light under the facility's roof: what every tile of the raid grid is lit by before any lamp, as the map's
    ///         <see cref="AmbientLight"/> reaches only what is open to space. Drawn over the ambient by its alpha (opaque
    ///         replaces it), and read the same way by the NPCs' sight. About 3.5% grey by default: nearly black, and too
    ///         dark for an NPC without night vision to see a player by.
    /// </summary>
    [DataField]
    public Color RoofLight = new(0.035f, 0.035f, 0.035f);

    /// <summary>
    ///     The air is the standard oxygen and nitrogen mixture at this temperature.
    /// </summary>
    [DataField]
    public float Temperature = Atmospherics.T20C;

    /// <summary>
    ///     Client parallax id (<c>ParallaxComponent</c> holds a string, as parallax is client-dependent).
    /// </summary>
    [DataField]
    public string Parallax = "KsRawBluespace";

    [DataField]
    public int InsertionCount = 2;

    [DataField]
    public int ExtractionCount = 2;

    /// <summary>
    ///     Steps by foot from the nearest insertion that an extraction point must be at least.
    /// </summary>
    [DataField]
    public int MinExtractionDistance = 40;

    [DataField]
    public int MinReachableRooms = 6;

    /// <summary>
    ///     On a sectored map: an insertion tile's walk to the nearest connector room's inner door is at least this many
    ///         times its straight distance to the core's square, so no way in leads straight to the core. 0: off.
    /// </summary>
    [DataField]
    public float MinCoreWalkRatio;

    /// <summary>
    ///     Seeds <c>seed</c>, <c>seed + 1</c>, ... are tried this many times before generation gives up.
    /// </summary>
    [DataField]
    public int GenerationAttempts = 3;

    /// <summary>
    ///     No NPC stands on a tile this many steps or fewer from an insertion.
    /// </summary>
    [DataField]
    public int NpcSafeDistance = 12;

    /// <summary>
    ///     The most NPCs one raid map is populated with, whatever the zones' budgets add up to. Rooms are filled in
    ///         random order, so a cap that is reached leaves some rooms empty, not a whole zone.
    /// </summary>
    [DataField]
    public int MaxNpcs = 60;

    /// <summary>
    ///     Distance zones (no <see cref="KsRaidZone.Ring"/> set): from the insertions inwards, ascending by
    ///         <see cref="KsRaidZone.MaxDistanceFraction"/>; the last catches the rest. Every raid has at least one
    ///         room in each, so a layout with fewer reachable rooms than zones is retried. With a structural core the
    ///         deepest zone is exactly the core's rooms and the one before it holds its connector rooms, besides the
    ///         outer rooms that fall in it.
    ///     Ring zones (<see cref="KsRaidZone.Ring"/> set on every one), for a sectored map: the
    ///         <see cref="KsRaidRing.Outer"/> zones are the kinds a sector can be, one drawn for each sector; then
    ///         exactly one <see cref="KsRaidRing.Belt"/> zone and one <see cref="KsRaidRing.Core"/> zone, the core's
    ///         last. A kind may be in no sector of a raid, so its zone has no room.
    /// </summary>
    [DataField(required: true)]
    public List<KsRaidZone> Zones = new();

    [DataField]
    public KsRaidDecoherenceSettings Decoherence = new();

    /// <summary>
    ///     The facility's power: a generator room in the core feeding the zones marked <see cref="KsRaidZone.Powered"/>
    ///         over the containment bus. Null: no power plant, and nothing on the map is touched.
    /// </summary>
    [DataField]
    public KsRaidPowerSettings? Power;

    /// <summary>
    ///     What guards the connector rooms, the only ways into the core, at their outer doors. Null: nothing does.
    /// </summary>
    [DataField]
    public KsRaidConnectorSecurity? ConnectorSecurity;

    /// <summary>
    ///     Where the turrets of every zone with <see cref="KsRaidZone.Turrets"/> are worked from. Null: turret zones get no
    ///         control room (a data bug, logged once at generation).
    /// </summary>
    [DataField]
    public KsRaidTurretControl? TurretControl;
}

/// <summary>
///     The turret control room's console and the signs that lead to it.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidTurretControl
{
    [DataField(required: true)]
    public EntProtoId Console;

    /// <summary>
    ///     Wall signs at the doors into a turret group: a laser warning. Null: none.
    /// </summary>
    [DataField]
    public EntProtoId? WarningSign;

    /// <summary>
    ///     Arrow signs at the belt side of each belt gate, pointing the walk to the control room. Null: none.
    /// </summary>
    [DataField]
    public EntProtoId? DirectionSign;

    /// <summary>
    ///     Sign beside the control room's door or doors. Null: none.
    /// </summary>
    [DataField]
    public EntProtoId? RoomSign;
}

/// <summary>
///     Turrets in each group (sector, or zone on an unsectored map) of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneTurrets
{
    [DataField(required: true)]
    public EntProtoId Turret;

    [DataField]
    public int MinPerGroup = 6;

    [DataField]
    public int MaxPerGroup = 9;

    /// <summary>
    ///     Odds of a site inside a room, facing a door.
    /// </summary>
    [DataField]
    public float EntranceWeight = 2f;

    /// <summary>
    ///     Odds of a site at a corridor corner or junction.
    /// </summary>
    [DataField]
    public float CornerWeight = 1f;

    /// <summary>
    ///     Chebyshev tiles between two turrets, at least.
    /// </summary>
    [DataField]
    public int MinSpacing = 6;

    /// <summary>
    ///     Straight-line tiles from every insertion and extraction tile; never less than the turret's range plus 4.
    /// </summary>
    [DataField]
    public float Clearance = 16f;
}

/// <summary>
///     Tripwire alarms in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneTripwires
{
    [DataField(required: true)]
    public EntProtoId Tripwire;

    [DataField]
    public int MinPerGroup = 2;

    [DataField]
    public int MaxPerGroup = 4;

    [DataField]
    public int MinSpacing = 10;

    /// <summary>
    ///     Steps by foot from every insertion that a tripwire is at least.
    /// </summary>
    [DataField]
    public int SafeDistance = 12;
}

/// <summary>
///     Rooms soaked in radiation in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneHotRooms
{
    [DataField]
    public int MinPerGroup = 1;

    [DataField]
    public int MaxPerGroup = 2;

    [DataField(required: true)]
    public EntProtoId Source;

    [DataField]
    public int SourcesPerRoom = 1;

    [DataField(required: true)]
    public ProtoId<EntityTablePrototype> Loot;

    [DataField]
    public int LootRolls = 3;

    [DataField]
    public EntProtoId? DoorSign;

    [DataField]
    public int MinFreeTiles = 12;
}

/// <summary>
///     Compartments breached to the void in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneBreaches
{
    [DataField]
    public int MinPerGroup = 2;

    [DataField]
    public int MaxPerGroup = 3;

    [DataField]
    public float IslandWeight = 1f;

    [DataField]
    public float CutWeight = 1f;

    /// <summary>
    ///     Band width in tiles.
    /// </summary>
    [DataField]
    public int Width = 2;

    [DataField]
    public ProtoId<EntityTablePrototype>? IslandLoot;

    [DataField]
    public int IslandLootRolls = 2;

    [DataField]
    public EntProtoId? DoorSign;

    /// <summary>
    ///     Invisible entity carrying the void area of a breach.
    /// </summary>
    [DataField]
    public EntProtoId? EdgeMarker;

    /// <summary>
    ///     A cut is worth carving only if walking round from one half to the other is at least this many steps.
    /// </summary>
    [DataField]
    public int MinDetour = 12;
}

/// <summary>
///     How each connector room of the core is guarded at its outer door: by a gate on the tile just inside the door,
///         or by a pair of forcefield generators on the two ends of a row of the room, a little way in. A connector
///         that has no row for the pair gets the gate instead.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidConnectorSecurity
{
    /// <summary>
    ///     Stands on the tile inside the outer door, so whoever comes through the door touches it. Never hard.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Gate;

    /// <summary>
    ///     One of a pair facing each other across a row of the room; the field they make is a wall until either is
    ///         switched off. Carries a <c>KsFieldGenerator</c>; the row is no longer than its range.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId ShieldGenerator;

    /// <summary>
    ///     The odds, relative to <see cref="ShieldGeneratorWeight"/>, that a guarded connector gets the gate.
    /// </summary>
    [DataField]
    public float GateWeight = 1f;

    [DataField]
    public float ShieldGeneratorWeight = 1f;

    /// <summary>
    ///     The chance, 0 to 1, that a connector is guarded at all.
    /// </summary>
    [DataField]
    public float Chance = 1f;

    /// <summary>
    ///     How many tiles in from the outer door the row of the forcefield pair is, counting the tile inside the door as
    ///         1; the next rows in are tried if this one has no room for the pair. At least 2, as the gate's tile is 1.
    /// </summary>
    [DataField]
    public int ShieldRowDepth = 2;
}

/// <summary>
///     Gates in the narrow places of a zone: single tiles of passage between walls, outside every room.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPassageSecurity
{
    [DataField(required: true)]
    public EntProtoId Gate;

    /// <summary>
    ///     The chance, 0 to 1, that a fitting passage gets a gate.
    /// </summary>
    [DataField]
    public float Chance = 0.5f;

    /// <summary>
    ///     The most gates one zone gets in its passages.
    /// </summary>
    [DataField]
    public int MaxPerZone = 3;

    /// <summary>
    ///     Gates stand at least this many tiles apart (the larger of the two axes), and from every other fixture and
    ///         the power plant.
    /// </summary>
    [DataField]
    public int MinSpacing = 6;

    /// <summary>
    ///     A passage is at least this many steps by foot from every insertion.
    /// </summary>
    [DataField]
    public int SafeDistance = 12;
}

/// <summary>
///     The plant every raid with power gets in its core (its generator room if it has one), and what it feeds.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPowerSettings
{
    /// <summary>
    ///     Supplies low voltage onto the cable under it; switched by hand.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Generator;

    /// <summary>
    ///     Stands beside the generator, takes its power from the cable under it, and is the map's bus source.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Injector;

    /// <summary>
    ///     Laid under both, joining them; no other cable touches it.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Cable;

    /// <summary>
    ///     What the facility's own power reaches: anchored entities matching it are fed by the bus in a powered zone,
    ///         and cut off from every cable, so dead, in any other.
    /// </summary>
    [DataField]
    public EntityWhitelist? Feed;
}

/// <summary>
///     Which ring of a sectored map a zone is: the sectors outside the belt, the belt round the core, or the core.
/// </summary>
public enum KsRaidRing : byte
{
    Outer,
    Belt,
    Core,
}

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
    ///     Fed by the raid's power bus (<see cref="KsRaidThemePrototype.Power"/>): its lights go out when the plant is
    ///         sabotaged. Corridors belong to the zone of the nearest room, the core's to the core.
    /// </summary>
    [DataField]
    public bool Powered;

    /// <summary>
    ///     Light that needs no power, placed on free room tiles like loot but never counted as loot: an unpowered zone's
    ///         only light. Use anchored structures, not items.
    /// </summary>
    [DataField]
    public ProtoId<EntityTablePrototype>? Lights;

    [DataField]
    public int LightRollsPerRoom;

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
}

/// <summary>
///     How a zone's population is kept up over a raid: one group of arrivals per sector (per zone on a map without
///         sectors) every <see cref="Interval"/> while it is below the number the zone planned for it.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneReinforcement
{
    /// <summary>
    ///     The share of the zone's planned NPCs that stand there at the opening; the rest are what arrivals top it up
    ///         to. Entries limited by <see cref="KsRaidNpcEntry.MaxPerRaid"/> always stand at the opening.
    /// </summary>
    [DataField]
    public float OpeningFraction = 0.33f;

    /// <summary>
    ///     Between one arrival and the next in one sector.
    /// </summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     The most NPCs one arrival brings, picked from the zone's uncapped entries by weight (each entry's
    ///         <see cref="KsRaidNpcEntry.Count"/> is ignored).
    /// </summary>
    [DataField]
    public int GroupSize = 2;

    /// <summary>
    ///     No arrivals when the raid has less time than this left.
    /// </summary>
    [DataField]
    public TimeSpan StopBeforeEnd = TimeSpan.FromMinutes(2);

    /// <summary>
    ///     Arrivals stand at least this many tiles from every contractor.
    /// </summary>
    [DataField]
    public float Clearance = 16f;

    /// <summary>
    ///     Arrivals stand where no contractor within this many tiles can see them.
    /// </summary>
    [DataField]
    public float SightRange = 20f;

    /// <summary>
    ///     When no tile is out of sight and clear of every contractor, the next try is this soon.
    /// </summary>
    [DataField]
    public TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Candidate tiles sight-checked for one arrival.
    /// </summary>
    [DataField]
    public int TilesTried = 24;
}

[DataDefinition]
public sealed partial class KsRaidNpcEntry
{
    /// <summary>
    ///     A mob, or a spawner entity that makes one.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Entity;

    [DataField]
    public float Cost = 1f;

    [DataField]
    public float Weight = 1f;

    /// <summary>
    ///     How many are spawned together, on nearby tiles of one room.
    /// </summary>
    [DataField]
    public int Count = 1;

    /// <summary>
    ///     The most of this entity one raid holds, over all its zones; a group of <see cref="Count"/> is never
    ///         started if it would pass this. Unset is no limit. Zones with such an entry are filled before the
    ///         others, so neither <see cref="KsRaidThemePrototype.MaxNpcs"/> nor a crowd of other kinds takes the
    ///         tiles first.
    /// </summary>
    [DataField]
    public int? MaxPerRaid;
}

/// <summary>
///     Raw bluespace, the void around the facility: what it does to whatever is left in it. Anything parented straight
///         to the raid map is in it. Off the facility's grid there is no gravity, so the engine already makes it float.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidDecoherenceSettings
{
    /// <summary>
    ///     How often a mob's decoherence is stepped; every rate below is per second and applied in steps this long.
    /// </summary>
    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Level 0 to 1, per second spent outside the facility. At 1 the mob is re-localised.
    /// </summary>
    [DataField]
    public float GainPerSecond = 0.04f;

    /// <summary>
    ///     Level lost per second back in the facility; the decoherence is gone at 0.
    /// </summary>
    [DataField]
    public float DecayPerSecond = 0.01f;

    /// <summary>
    ///     Per second outside, at level 1, scaled linearly by the level, so it ramps up the longer a mob stays out.
    /// </summary>
    [DataField]
    public DamageSpecifier DamagePerSecond = new();

    /// <summary>
    ///     Dealt on re-localisation, into a room of the deepest zone.
    /// </summary>
    [DataField]
    public DamageSpecifier RelocationDamage = new();

    /// <summary>
    ///     How long a re-localised mob is paralysed; what it held is dropped.
    /// </summary>
    [DataField]
    public TimeSpan RelocationStun = TimeSpan.FromSeconds(6);

    /// <summary>
    ///     A loose item outside the facility for this long is gone for good.
    /// </summary>
    [DataField]
    public TimeSpan ItemLossDelay = TimeSpan.FromSeconds(5);
}
