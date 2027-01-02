using System.Numerics;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     On a person pinned under crew vehicles. Exists only while they are, which is all the release sweep looks at.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause, UnsavedComponent]
[Access(typeof(KsCrewVehiclePinSystem), typeof(KsCrewVehicleWallPinSystem), typeof(KsCrewVehiclePinEscapeSystem))]
public sealed partial class KsCrewVehiclePinnedComponent : Component
{
    /// <summary>
    ///     The hulls pinning them. Several, as for <c>KsCrewVehicleUnderHullComponent</c>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public HashSet<EntityUid> UnderHulls = new();

    /// <summary>
    ///     The hulls pressing them, standing, against something that won't give. They go when the hull backs off.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public HashSet<EntityUid> WallHulls = new();

    /// <summary>
    ///     When the hulls pressing them next hurt them. Server only.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextDamage;

    /// <summary>
    ///     Where each hull was, relative to its parent, when it pinned them. Server only: it alone releases.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<EntityUid, (Vector2 Position, Angle Rotation)> Poses = new();

    /// <summary>
    ///     The escape under way, if any. Server only.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public DoAfterId? Escape;

    /// <summary>
    ///     Set while they break free, so their release is not announced a second time. Server only.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Escaped;
}
