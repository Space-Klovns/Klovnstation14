namespace Content.Server._KS14.Portal.Shuffle;

/// <summary>
///     A view portal doorway whose link <see cref="KsPortalShuffleSystem"/> may change, on a map with
///         <see cref="KsPortalShuffleComponent"/>.
/// </summary>
[RegisterComponent]
public sealed partial class KsShuffledDoorwayComponent : Component
{
    /// <summary>
    ///     Which room the doorway belongs to. Areas joined by open floor share a number.
    /// </summary>
    [DataField]
    public int Room;

    /// <summary>
    ///     Whether the room is on the doorway's local +Y side. A doorway is only ever linked to one with the
    ///         other value, as someone crossing would otherwise come out behind it.
    /// </summary>
    [DataField]
    public bool RoomAhead;

    /// <summary>
    ///     Whether the doorway keeps its link. It still counts as a way between the two rooms.
    /// </summary>
    [DataField]
    public bool Fixed;
}
