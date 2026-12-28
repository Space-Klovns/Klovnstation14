namespace Content.Server._KS14.Sensors.Consoles;

/// <summary>
///     On a grid whose consoles have been sent coverage fans: its world yaw as of then, so the tick can force a push when
///         the hull turns. Fan boundaries go over the wire world-oriented, which the client cannot turn with the hull, so
///         in a quiet sector a yawing ship would otherwise keep drawing its hull-shadow notches at their old bearing.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsSensorCoverageSystem))]
public sealed partial class KsSensorPushYawComponent : Component
{
    /// <summary>
    ///     In radians.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public double Yaw;
}
