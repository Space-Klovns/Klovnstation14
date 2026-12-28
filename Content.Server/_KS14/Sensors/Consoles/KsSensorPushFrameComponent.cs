using Robust.Shared.Map;

namespace Content.Server._KS14.Sensors.Consoles;

/// <summary>
///     On a grid whose consoles have been sent coverage fans: where it was then, so the tick can force a push when
///         the hull turns or changes maps. Fan boundaries go over the wire world-oriented, which the client cannot turn
///         with the hull, so in a quiet sector a yawing ship would otherwise keep drawing its hull-shadow notches at
///         their old bearing. And one that left for another map would keep showing what it left behind.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsSensorCoverageSystem))]
public sealed partial class KsSensorPushFrameComponent : Component
{
    /// <summary>
    ///     In radians.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public double Yaw;

    [ViewVariables(VVAccess.ReadOnly)]
    public MapId MapId;
}
