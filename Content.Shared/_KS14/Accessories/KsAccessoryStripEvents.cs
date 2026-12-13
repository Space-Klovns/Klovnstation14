using Content.Shared.DoAfter;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._KS14.Accessories;

/// <summary>
///     Attaching or detaching an accessory on another person's jumpsuit finished waiting. The accessory is the
///     do-after's used entity.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsAccessoryDoAfterEvent : DoAfterEvent
{
    [DataField]
    public bool Attach;

    public KsAccessoryDoAfterEvent(bool attach)
    {
        Attach = attach;
    }

    public override DoAfterEvent Clone() => this;
}

/// <summary>
///     Sent from the strip window to attach (an accessory the user holds) or detach (one on the wearer's jumpsuit).
/// </summary>
[Serializable, NetSerializable]
public sealed class KsStripAccessoryButtonPressed(NetEntity accessory, bool attach) : BoundUserInterfaceMessage
{
    public readonly NetEntity Accessory = accessory;
    public readonly bool Attach = attach;
}
