using Content.Shared.Body;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Klovnmed.ItemLimb;

/// <summary>
///     On an item made into a limb by <see cref="KsSharedItemLimbSystem"/>, by a <see cref="KsItemLimbRulePrototype"/>.
///         Added while it is being attached, and taken off with the organ components it brought once it leaves the
///         body. What it does there is its body's <see cref="KsItemLimbSlot"/> for <see cref="Category"/>.
/// </summary>
/// <remarks>
///     Networked because <see cref="OrganComponent.Category"/> isn't: each side copies <see cref="Category"/> onto the
///         organ.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(KsSharedItemLimbSystem))]
public sealed partial class KsItemLimbComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<OrganCategoryPrototype> Category;

    [DataField, AutoNetworkedField]
    public ProtoId<KsItemLimbRulePrototype> Rule;

    /// <summary>
    ///     Whether the item couldn't be damaged before, so what lets it be is taken off again with the rest.
    /// </summary>
    [DataField]
    public bool MadeDamageable;
}

[Serializable, NetSerializable]
public enum KsItemLimbKind : byte
{
    Hand,
    Arm,
    Foot,
    Leg,
}
