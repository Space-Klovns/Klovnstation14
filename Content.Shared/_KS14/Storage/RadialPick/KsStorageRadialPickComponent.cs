using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Storage.RadialPick;

/// <summary>
///     On a storage: activating it opens a radial menu of what it holds, and picking one puts it in hand, as taking a
///         specific tool from tg's surgery tray. Its storage window is still a verb away.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsStorageRadialPickComponent : Component;

[Serializable, NetSerializable]
public enum KsStorageRadialPickUiKey : byte
{
    Key,
}

/// <summary>
///     Takes <see cref="Item"/> out of the storage into the user's hand.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsStorageRadialPickMessage(NetEntity item) : BoundUserInterfaceMessage
{
    public readonly NetEntity Item = item;
}
