using Robust.Shared.GameStates;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Extraction.Ownership;

/// <summary>
///     Marks a mob as the body a player was given for a raid. A player's earlier bodies are no longer them, so this
///     body, and the items it holds, are kept away from the same player's other bodies.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsRaidOwnershipSystem))]
public sealed partial class KsRaidBodyComponent : Component
{
    /// <summary>
    ///     The player this body was spawned for. Set once, by <see cref="KsRaidOwnershipSystem.SetOwner"/>.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public NetUserId UserId;
}
