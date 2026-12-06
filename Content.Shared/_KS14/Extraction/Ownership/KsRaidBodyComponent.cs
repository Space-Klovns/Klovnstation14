using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Ownership;

/// <summary>
///     Marks a mob as the body a player was given for a raid. A player's earlier bodies are no longer them, so this
///     body, and the items it holds, are kept away from the same player's other bodies.
/// </summary>
/// <remarks>
///     Each client is sent only whether the body is one of its own player's (<see cref="KsRaidBodyComponentState"/>),
///         never whose it is: an account id on every body would let a modified client map bodies to accounts.
/// </remarks>
[RegisterComponent, NetworkedComponent, Access(typeof(KsRaidOwnershipSystem))]
public sealed partial class KsRaidBodyComponent : Component
{
    /// <summary>
    ///     The player this body was spawned for. Set by <see cref="KsRaidOwnershipSystem.SetOwner"/>. Server only:
    ///         never sent, so a client's copy is the default.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public NetUserId UserId;

    /// <summary>
    ///     On a client: whether this body was spawned for the client's own player, as of the last state. What the
    ///         client's predicted refusals go by.
    /// </summary>
    [ViewVariables]
    public bool IsLocalPlayers;
}

/// <summary>
///     A raid body as one player is sent it: <paramref name="IsMine"/> is about that player.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsRaidBodyComponentState(bool isMine) : ComponentState
{
    public bool IsMine = isMine;
}
