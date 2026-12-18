using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Construction.NodeLayers;

/// <summary>
///     Shows sprite layers while something under construction is on a node, as an open ribcage while a patient's is
///         sawn open. Only the server knows the node, so it mirrors it here.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(KsConstructionNodeLayersSystem))]
public sealed partial class KsConstructionNodeLayersComponent : Component
{
    /// <summary>
    ///     The sprite layers, by map key, shown on each node. Every one listed is hidden on any other node.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<string, List<string>> Layers = new();

    /// <summary>
    ///     The node it is on, if it is one of <see cref="Layers"/>.
    /// </summary>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public string? Node;
}
