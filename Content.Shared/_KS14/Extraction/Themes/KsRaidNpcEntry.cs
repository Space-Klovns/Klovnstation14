using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes;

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
