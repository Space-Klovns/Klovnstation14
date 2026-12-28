using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Sensors.Consoles;

/// <summary>
///     On a grid whose consoles have been sent coverage fans: where it was then and when, so the tick can force a push
///         when the hull moves, turns or changes maps, and now and then for a door or a wall that changed what the
///         sensors can see. Fan boundaries go over the wire world-oriented and cut where a hull was in the way, so in a
///         quiet sector a ship would otherwise keep drawing its hull-shadow notches where they no longer are. And one
///         that left for another map would keep showing what it left behind.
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

    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 Position;

    [ViewVariables(VVAccess.ReadOnly)]
    public GameTick BuiltTick;
}
