using Content.Shared.Atmos;
using Content.Shared.Damage;
using Content.Shared.EntityTable;
using Content.Shared.Procedural;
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

    [DataField]
    public Color AmbientLight = Color.FromHex("#4a4f63");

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
    ///     From the insertions inwards, ascending by <see cref="KsRaidZone.MaxDistanceFraction"/>; the last catches the
    ///         rest. Every raid has at least one room in each, so a layout with fewer reachable rooms than zones is
    ///         retried.
    /// </summary>
    [DataField(required: true)]
    public List<KsRaidZone> Zones = new();

    [DataField]
    public KsRaidDecoherenceSettings Decoherence = new();
}

[DataDefinition]
public sealed partial class KsRaidZone
{
    /// <summary>
    ///     The zone holds the rooms at most this far from the nearest insertion, as a fraction of the distance of the
    ///         farthest room, so zones scale with the map. Where this would leave a zone empty, the rooms nearest its
    ///         edge are moved into it, so none ever is.
    /// </summary>
    [DataField]
    public float MaxDistanceFraction = 1f;

    [DataField]
    public float NpcBudgetPerRoom;

    [DataField]
    public List<KsRaidNpcEntry> Npcs = new();

    [DataField]
    public ProtoId<EntityTablePrototype>? Loot;

    [DataField]
    public int LootRollsPerRoom;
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

[DataDefinition]
public sealed partial class KsRaidDecoherenceSettings
{
    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Level 0 to 1, per second spent outside the facility.
    /// </summary>
    [DataField]
    public float GainPerSecond = 0.04f;

    [DataField]
    public float DecayPerSecond = 0.01f;

    /// <summary>
    ///     At level 1, scaled linearly by the level.
    /// </summary>
    [DataField]
    public DamageSpecifier DamagePerSecond = new();

    [DataField]
    public EntProtoId WeightlessEffect = "KsStatusEffectRawBluespaceWeightless";

    [DataField]
    public DamageSpecifier RelocationDamage = new();

    [DataField]
    public TimeSpan RelocationStun = TimeSpan.FromSeconds(6);

    [DataField]
    public TimeSpan ItemLossDelay = TimeSpan.FromSeconds(5);
}
