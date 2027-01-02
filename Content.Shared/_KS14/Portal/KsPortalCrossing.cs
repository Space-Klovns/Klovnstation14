using System.Numerics;
using Robust.Shared.Map;

namespace Content.Shared._KS14.Portal;

/// <summary>
///     One trip through a portal: the doorway crossed, and the one it leads out of.
/// </summary>
/// <param name="PortalRotation">The portal's own rotation, which is what where the traveller lands follows.</param>
/// <param name="DoorwayRotation">The rotation of the doorway it crossed, which differs for a facing doorway.</param>
public readonly record struct KsPortalCrossing(
    Entity<KsPortalViewComponent> Portal,
    Vector2 PortalPosition,
    Angle PortalRotation,
    Angle DoorwayRotation,
    Entity<KsPortalViewComponent> Destination,
    MapId DestinationMapId,
    Vector2 DestinationPosition,
    Angle DestinationRotation)
{
    /// <summary>
    ///     How far whoever crosses is turned.
    /// </summary>
    public Angle RelativeRotation => KsPortalTransform.GetRelativeRotation(PortalRotation, DestinationRotation);

    /// <summary>
    ///     The rotation of the doorway it comes out of, as it went in.
    /// </summary>
    public Angle DestinationDoorwayRotation => DoorwayRotation + RelativeRotation;
}
