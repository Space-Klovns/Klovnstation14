using Content.Shared.Body;
using Content.Shared.DoAfter;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Klovnmed.MeleeDismemberment;

/// <summary>
///     Raised on the weapon at the end of each swing at a body part.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsMeleeDismemberDoAfterEvent : DoAfterEvent
{
    [DataField]
    public ProtoId<OrganCategoryPrototype> Category;

    public KsMeleeDismemberDoAfterEvent(ProtoId<OrganCategoryPrototype> category)
    {
        Category = category;
    }

    // Never changed once made.
    public override DoAfterEvent Clone() => this;
}
