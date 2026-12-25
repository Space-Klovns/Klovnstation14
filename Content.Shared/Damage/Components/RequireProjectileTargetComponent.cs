using Content.Shared.Damage.Systems;
using Robust.Shared.GameStates;

namespace Content.Shared.Damage.Components;

/// <summary>
/// Prevent the object from getting hit by projetiles unless you target the object.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(RequireProjectileTargetSystem))]
public sealed partial class RequireProjectileTargetComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Active = true;

    // KS14 start: added
    /// <summary>
    ///     When <see cref="Active"/> last became true: a shot that lagged behind that was fired at something that did not
    ///         yet need aiming at (<see cref="RequireProjectileTargetSystem.KsRequiresTarget"/>).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan KsActiveSince;
    // KS14 end
}
