using Content.Shared.Body;
using Content.Shared.Hands.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.ItemLimb;

/// <summary>
///     On a body: where items can be attached as limbs (<see cref="KsItemLimbRulePrototype"/>), what each such limb
///         does for it, and how it is drawn. Slots are tried in order.
/// </summary>
[RegisterComponent]
public sealed partial class KsItemLimbSlotsComponent : Component
{
    [DataField(required: true)]
    public List<KsItemLimbSlot> Slots = new();
}

[DataDefinition]
public sealed partial class KsItemLimbSlot
{
    [DataField(required: true)]
    public ProtoId<OrganCategoryPrototype> Category;

    [DataField(required: true)]
    public KsItemLimbKind Kind;

    /// <summary>
    ///     The hand it gives its body, holding it, or null if it isn't held in one.
    /// </summary>
    [DataField]
    public string? Hand;

    [DataField]
    public HandLocation Location = HandLocation.Middle;

    /// <summary>
    ///     Categories it does the work of, as a whole leg does the foot's (<c>KsOrganStandsInFor</c>).
    /// </summary>
    [DataField]
    public List<ProtoId<OrganCategoryPrototype>> StandsInFor = new();

    /// <summary>
    ///     Speed of a body standing on it, or null if it isn't stood on. Not stacked: a body moves at the speed of its
    ///         first such limb.
    /// </summary>
    [DataField]
    public float? SpeedModifier;

    /// <summary>
    ///     Whether, if it is a melee weapon, it hurts a mob lying down that its body steps onto.
    /// </summary>
    [DataField]
    public bool Tramples;

    /// <summary>
    ///     The body's sprite layer it is drawn on.
    /// </summary>
    [DataField(required: true)]
    public Enum Layer = default!;

    /// <summary>
    ///     How it is drawn, unless its rule draws it its own way. Null draws a hand as the item held in it.
    /// </summary>
    [DataField]
    public PrototypeLayerData? Sprite;
}
