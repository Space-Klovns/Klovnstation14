using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// Some attackers cannot strike or shove this in melee, and their wide swings pass over it.
/// </summary>
/// <remarks>
/// Clients predict the refusal, so list only what every client can see on the attacker.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsMeleeImmuneToComponent : Component
{
    /// <summary>
    /// The attackers it is safe from.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public EntityWhitelist Attackers = new();
}
