using Content.Shared.Body;
using Content.Shared.Item;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.ItemLimb;

/// <summary>
///     Which items can be attached as which kinds of limb (<see cref="KsItemLimbComponent"/>). An item takes the first
///         rule, by <see cref="Priority"/>, that it matches.
/// </summary>
[Prototype]
public sealed partial class KsItemLimbRulePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Higher is tried first.
    /// </summary>
    [DataField]
    public int Priority;

    [DataField]
    public EntityWhitelist? Whitelist;

    /// <summary>
    ///     Item sizes it takes, or any if null. Apart from <see cref="Whitelist"/>, whose sizes can't be combined with
    ///         its components.
    /// </summary>
    [DataField]
    public List<ProtoId<ItemSizePrototype>>? Sizes;

    /// <summary>
    ///     Kinds of limb it can be, matched against the body's <see cref="KsItemLimbSlotsComponent"/>.
    /// </summary>
    [DataField(required: true)]
    public List<KsItemLimbKind> Kinds = new();

    /// <summary>
    ///     How it is drawn in each category, over the slot's own sprite: a chainsaw has its own arm.
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<OrganCategoryPrototype>, PrototypeLayerData> Layers = new();
}
