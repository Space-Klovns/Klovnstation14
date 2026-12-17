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
    ///     Said of a limb that is a body part; takes <c>target</c> and <c>part</c>, the limb with its species.
    /// </summary>
    [DataField]
    public LocId PresentMessage = "ks-body-component-limb-present";

    /// <summary>
    ///     Said of something standing in for a limb, as a chainsaw for an arm; takes <c>target</c>, <c>organ</c>,
    ///         what fills it, and <c>part</c>, the limb.
    /// </summary>
    [DataField]
    public LocId StandInMessage = "ks-body-component-limb-stand-in";

    /// <summary>
    ///     Prefix of a limb's name, before its category's id; the name takes <c>species</c>, or "none".
    /// </summary>
    [DataField]
    public string LimbLabelPrefix = "ks-body-limb-";

    /// <summary>
    ///     Prefix of a species' name for its limbs, before the markings group of the limb's organ.
    ///         A group with no name here leaves the species out.
    /// </summary>
    [DataField]
    public string SpeciesLabelPrefix = "ks-body-species-";
}
