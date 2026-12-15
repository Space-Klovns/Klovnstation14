// KS14: moved from Content.Server/Gatherable/Components to Content.Shared/Gatherable/Components so gathering can be predicted.
using Robust.Shared.GameStates;

namespace Content.Shared.Gatherable.Components;

/// <summary>
/// Destroys a gatherable entity when colliding with it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(GatherableSystem))]
public sealed partial class GatheringProjectileComponent : Component
{
    /// <summary>
    /// How many more times we can gather.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Amount = 1;

    // KS14
    /// <summary>
    ///     Is this entity deleted immediately upon making contact with
    ///         something that can't be gathered?
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), DataField]
    public bool DeleteOnUngatherable = true;
}
