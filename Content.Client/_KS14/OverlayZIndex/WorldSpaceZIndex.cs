using Robust.Shared.Enums;

namespace Content.Client._KS14.OverlayZIndex;

/// <summary>
///     Draw order of the overlays in <see cref="OverlaySpace.WorldSpace"/> that have to come before the screen effects,
///         first to last. Members have no values on purpose: the order they are written in is the order they draw in,
///         and an overlay's <see cref="Overlay.ZIndex"/> is
///         <see cref="OverlayZIndexExtensions.ToZIndex(WorldSpaceZIndex)"/>.
/// </summary>
public enum WorldSpaceZIndex
{
    /// <summary>
    ///     What is seen through a view portal.
    /// </summary>
    PortalView,

    /// <summary>
    ///     Where an overlay with no <see cref="Overlay.ZIndex"/> draws, as most screen effects do.
    /// </summary>
    Default,
}
