using Robust.Shared.GameStates;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Extraction.Ownership;

/// <summary>
///     On an item a raid body held or wore. Stops the same player's other bodies from taking it back.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsRaidOwnershipSystem))]
public sealed partial class KsRaidLastHolderComponent : Component
{
    /// <summary>
    ///     The raid body that last held or wore this item. Kept after that body is deleted.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? BodyUid;

    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public NetUserId UserId;
}
