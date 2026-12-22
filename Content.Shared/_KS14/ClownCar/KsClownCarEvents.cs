using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.ClownCar;

/// <summary>
///     Entering a clown car by dragging yourself onto it, raised on the car.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsClownCarEnterDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
///     Leaving a clown car through its exit action, raised on the car for its driver.
/// </summary>
public sealed partial class KsClownCarExitActionEvent : InstantActionEvent;

/// <summary>
///     Dropping a banana peel behind a clown car through its driver action, raised on the car.
/// </summary>
public sealed partial class KsClownCarDropPeelActionEvent : InstantActionEvent;
