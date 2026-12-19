using Content.Shared.Body;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.OrganStandsInFor;

/// <summary>
///     On an organ that does the work of others its body hasn't got, as a peg for a whole leg stands in for the foot
///         under it, or a chainsaw for an arm for the hand. Checks of what a body has that ask
///         <see cref="BodyHierarchySystem.HasOrganOrStandIn"/>, as <c>WormWithoutOrgans</c>'s, count them as present
///         while it is, and an improper prosthetic blocks the inventory slots they need.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsOrganStandsInForComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public List<ProtoId<OrganCategoryPrototype>> Categories = [];

}
