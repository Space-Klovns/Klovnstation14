using Content.Shared.Body;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.LimbVisibility;

/// <summary>
///     On a body: the limbs its health examine tells about, each by what fills it or that it is missing, unless
///         something worn in one of the inventory slots that cover it hides it.
/// </summary>
[RegisterComponent]
public sealed partial class KsLimbVisibilityComponent : Component
{
    /// <summary>
    ///     Each limb, in the order told, and the slots whose clothing covers it.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<ProtoId<OrganCategoryPrototype>, List<string>> CoveredBy = new();

    /// <summary>
    ///     Said of a limb that is there; takes <c>part</c> and <c>organ</c>, what fills it.
    /// </summary>
    [DataField]
    public LocId PresentMessage = "ks-body-component-limb-present";

    /// <summary>
    ///     Prefix of a limb's name, before its category's id.
    /// </summary>
    [DataField]
    public string PartLabelPrefix = "ks-body-part-";
}
