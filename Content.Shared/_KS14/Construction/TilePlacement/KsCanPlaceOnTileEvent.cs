using Robust.Shared.Map;

namespace Content.Shared._KS14.Construction.TilePlacement;

/// <summary>
///     Asks whether a <see cref="KsPlaceOnTileComponent"/> item may build on the tile at <see cref="Location"/>, beyond
///         what the tile itself allows. Broadcast by <see cref="KsPlaceOnTileSystem.CanPlace"/>, so it is raised for
///         placing only: an item used on something that takes it (a stack to merge into, a crate) never asks.
/// </summary>
/// <remarks>
///     Pure: handlers only set <see cref="Cancelled"/> and <see cref="Message"/>.
/// </remarks>
[ByRefEvent]
public record struct KsCanPlaceOnTileEvent(EntityCoordinates Location)
{
    public bool Cancelled;

    /// <summary>
    ///     Shown to the builder when <see cref="Cancelled"/>, instead of the item's own refusal; that when null.
    /// </summary>
    public LocId? Message;
}
