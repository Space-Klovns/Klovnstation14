using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Exits;

/// <summary>
///     One conditional extraction point a <see cref="KsRaidExitMix"/> can draw, and how often against the others. What
///         the kind needs (cargo for a crate pad, power for a pod bay) is on its own prototype, not here.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidExitKind
{
    [DataField(required: true)]
    public EntProtoId Prototype;

    [DataField]
    public float Weight = 1f;

    /// <summary>
    ///     A room of its own that is this kind's whole exit, placed in the dungeon as a special room: the kind's
    ///         <see cref="Prototype"/> is then what the room's map holds (its entities are the exit's points), and
    ///         nothing is spawned for the kind on a tile. The one exit stands on the room's middle tile, and keeps the
    ///         exit rules (distance from insertions, a way to it). Null: the kind is one entity on a free room tile.
    /// </summary>
    [DataField]
    public KsRaidSpecialRoom? Room;
}
