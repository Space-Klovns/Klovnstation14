using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     A room of its own a raid places exactly once when <see cref="When"/> holds, in a room slot of
///         <see cref="Ring"/>. Its template is placed as drawn, with the doors its dungeonRoom declares (ksDoors), and
///         the raid adds to it only what the room's ksFill allows.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidSpecialRoom
{
    [DataField(required: true)]
    public ProtoId<DungeonRoomPrototype> Room;

    /// <summary>
    ///     The ring of a sectored map whose slots the room may take: <see cref="KsRaidRing.Outer"/> or
    ///         <see cref="KsRaidRing.Belt"/> (core rooms are not pack rooms). Themes with distance zones place it in any
    ///         slot.
    /// </summary>
    [DataField]
    public KsRaidRing Ring = KsRaidRing.Outer;

    [DataField]
    public KsRaidSpecialRoomCondition When = KsRaidSpecialRoomCondition.Always;
}

public enum KsRaidSpecialRoomCondition : byte
{
    /// <summary>
    ///     Every raid of the theme.
    /// </summary>
    Always,

    /// <summary>
    ///     A raid in which some zone that has rooms has turrets, and the theme says where they are worked from
    ///         (<see cref="KsRaidThemePrototype.TurretControl"/>): on a sectored map a sector's drawn kind, the belt or
    ///         the core; otherwise any zone.
    /// </summary>
    Turrets,
}
