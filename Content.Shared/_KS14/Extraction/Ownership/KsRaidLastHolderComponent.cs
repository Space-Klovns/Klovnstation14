using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Ownership;

/// <summary>
///     On an item a raid body held or wore. Stops the same player's other bodies from taking it back.
/// </summary>
/// <remarks>
///     Each client is sent only whether one of its own player's bodies held it last, and which
///         (<see cref="KsRaidLastHolderComponentState"/>), never whose it was.
/// </remarks>
[RegisterComponent, NetworkedComponent, Access(typeof(KsRaidOwnershipSystem))]
public sealed partial class KsRaidLastHolderComponent : Component
{
    /// <summary>
    ///     The raid body that last held or wore this item. Kept after that body is deleted. On a client, set only when
    ///         <see cref="HeldByLocalPlayer"/>.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? BodyUid;

    /// <summary>
    ///     The player of <see cref="BodyUid"/>. Server only: never sent, so a client's copy is the default.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public NetUserId UserId;

    /// <summary>
    ///     On a client: whether a body of the client's own player held or wore this last, as of the last state.
    /// </summary>
    [ViewVariables]
    public bool HeldByLocalPlayer;
}

/// <summary>
///     An item's last holder as one player is sent it: whether that player's body held it, and if so which. Another
///         player's body is never named.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsRaidLastHolderComponentState(bool heldByMe, NetEntity? bodyNetEntity) : ComponentState
{
    public bool HeldByMe = heldByMe;
    public NetEntity? BodyNetEntity = bodyNetEntity;
}
