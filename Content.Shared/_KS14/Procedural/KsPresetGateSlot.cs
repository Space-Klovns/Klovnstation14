namespace Content.Shared._KS14.Procedural;

/// <summary>
///     A place for a gate room in a sectored dungeon preset (<c>ksGates</c>).
/// </summary>
[DataDefinition]
public sealed partial class KsPresetGateSlot
{
    /// <summary>
    ///     3x5 or 5x3, in preset tiles (right and top excluded). Its long axis crosses the wall; the door past the
    ///         middle of each short end is in a different one of the wall's two areas.
    /// </summary>
    [DataField(required: true)]
    public Box2i Bounds;

    [DataField(required: true)]
    public KsGateWall Wall;
}

/// <summary>
///     What a gate crosses: the belt's edge (an outer sector to the belt) or a bulkhead (two neighbouring sectors).
/// </summary>
public enum KsGateWall : byte
{
    Belt,
    Bulkhead,
}
