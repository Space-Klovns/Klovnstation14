using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// Some attackers cannot strike or shove this in melee, and their wide swings pass over it.
/// </summary>
/// <remarks>
/// Set it on the prototype, as the list is not sent to clients, which predict the refusal. For the same reason, list only
/// what every client can see on the attacker.
/// </remarks>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsMeleeImmuneToComponent : Component
{
    /// <summary>
    /// The attackers it is safe from.
    /// </summary>
    [DataField(required: true)]
    public EntityWhitelist Attackers = new();
}
