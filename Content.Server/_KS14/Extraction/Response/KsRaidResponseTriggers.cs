using Content.Shared.NPC.Prototypes;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     Something that sets the raid's response off. Data only: <see cref="KsRaidResponseSystem"/> watches for each kind.
/// </summary>
[ImplicitDataDefinitionForInheritors]
public abstract partial class KsRaidResponseTrigger;

/// <summary>
///     A contractor stands in zone <see cref="Zone"/> or deeper: in a room of it, or on a corridor tile nearest one.
/// </summary>
public sealed partial class KsRaidResponseZoneEntered : KsRaidResponseTrigger
{
    /// <summary>
    ///     -1: the deepest zone, which on a map with a core is the whole core, corridors included.
    /// </summary>
    [DataField]
    public int Zone = -1;
}

/// <summary>
///     A contractor takes an item, into hands, a slot or a bag they carry, that lay in zone <see cref="MinZone"/> or
///         deeper when the raid started.
/// </summary>
public sealed partial class KsRaidResponseItemTaken : KsRaidResponseTrigger
{
    /// <summary>
    ///     -1: the deepest zone.
    /// </summary>
    [DataField]
    public int MinZone = -1;

    /// <summary>
    ///     The items watched; null: any item.
    /// </summary>
    [DataField]
    public EntityWhitelist? Whitelist;
}

/// <summary>
///     <see cref="Count"/> mobs of any of <see cref="Factions"/> died on the raid map.
/// </summary>
public sealed partial class KsRaidResponseGarrisonKilled : KsRaidResponseTrigger
{
    [DataField]
    public int Count = 6;

    [DataField(required: true)]
    public List<ProtoId<NpcFactionPrototype>> Factions = new();

    /// <summary>
    ///     Only deaths a contractor of the raid caused count: one still present (<c>KsRaidContractorSystem.IsPresent</c>), not a ghost or a body its player left.
    /// </summary>
    [DataField]
    public bool ByContractors = true;
}

/// <summary>
///     The raid facility's power went down: the generator switched off, a cable cut, the plant unanchored or destroyed.
/// </summary>
public sealed partial class KsRaidResponsePowerLost : KsRaidResponseTrigger;

/// <summary>
///     The raid's time left fell to <see cref="Remaining"/>.
/// </summary>
public sealed partial class KsRaidResponseTimeRemaining : KsRaidResponseTrigger
{
    [DataField(required: true)]
    public TimeSpan Remaining;
}
