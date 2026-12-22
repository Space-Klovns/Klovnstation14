using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// Raised on a crawler to ask whether it may climb into an opening. Handlers may only set <see cref="Cancelled"/>.
/// </summary>
[ByRefEvent]
public record struct KsCanEnterVentEvent(EntityUid Opening, bool Cancelled = false);

[Serializable, NetSerializable]
public sealed partial class KsVentEnterDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class KsVentLeaveDoAfterEvent : SimpleDoAfterEvent;

public sealed partial class KsVentLeaveActionEvent : InstantActionEvent;

/// <summary>
/// The sender wants to travel to an outlet of the <see cref="KsVentMapComponent"/> they were sent.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVentChooseOutletEvent(int revision, int outlet) : EntityEventArgs
{
    public readonly int Revision = revision;
    public readonly int Outlet = outlet;
}

/// <summary>
/// The sender wants to stop where they are in the pipes.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVentStopEvent : EntityEventArgs;

/// <summary>
/// The sender wants to climb out of the outlet they are at.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVentLeaveEvent : EntityEventArgs;
