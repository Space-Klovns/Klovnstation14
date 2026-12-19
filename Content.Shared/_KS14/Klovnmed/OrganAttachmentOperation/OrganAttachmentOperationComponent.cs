using Content.Shared.Body;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Klovnmed.OrganAttachmentOperation;

/// <summary>
///     Allows organs to be attached to this entity, if its a body or another organ.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class OrganAttachmentOperationComponent : Component
{
    /// <summary>
    ///     Organ categories that can be attached.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public HashSet<ProtoId<OrganCategoryPrototype>> BaseOrganCategories = [];

    /// <summary>
    ///     Dictionary that describes what organs (key) go into which other organs (value).
    ///         If there is no value for a specific organ being inserted, it will just be inserted
    ///         at the root of the hierarchy: the body.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public Dictionary<ProtoId<OrganCategoryPrototype>, ProtoId<OrganCategoryPrototype>> OrganRoutes = [];

    /// <summary>
    ///     Whether the entity must be lying down, or prone, for anything to be attached, as a patient for surgery.
    /// </summary>
    [DataField]
    public bool KsRequireLyingDown;

    /// <summary>
    ///     Inventory slots that must be empty for anything to be attached, as no suit over a patient.
    /// </summary>
    [DataField]
    public List<string> KsBlockingSlots = new();

    /// <summary>
    ///     Told the user when <see cref="KsRequireLyingDown"/> isn't met; takes <c>target</c>.
    /// </summary>
    [DataField]
    public LocId KsNotLyingDownMessage = "ks-construction-condition-lying-down";

    /// <summary>
    ///     Told the user about something worn in one of <see cref="KsBlockingSlots"/>; takes <c>target</c> and
    ///         <c>item</c>.
    /// </summary>
    [DataField]
    public LocId KsSlotInTheWayMessage = "ks-construction-condition-slot-empty";

    /// <summary>
    ///     The surgery menu's label for inserting what is held as a category; takes <c>item</c> and <c>part</c>.
    /// </summary>
    [DataField]
    public LocId KsAttachLabel = "ks-surgery-option-attach";

    /// <summary>
    ///     Prefix of a category's name in <see cref="KsAttachLabel"/>, before its id.
    /// </summary>
    [DataField]
    public string KsPartLabelPrefix = "ks-surgery-part-";

    /// <summary>
    ///     What the surgery menu shows for inserting what is held, if it is offered there at all.
    /// </summary>
    [DataField]
    public SpriteSpecifier? KsInsertIcon;

    /// <summary>
    ///     The surgery menu group (a body part) inserting something as each category is under, as a hand under its arm.
    ///         One without is at the top of the menu.
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<OrganCategoryPrototype>, string> KsCategoryGroups = new();
}

/// <summary>
///     Raised on something with <see cref="OrganAttachmentOperationComponent"/> to
///         attempt to cancel an organ attachment if necessary, with the category of the organ being attached.
///
///     This will be raised every tick during doafters.
/// </summary>
[ByRefEvent]
public record struct CanAttachOrganEvent(bool Cancelled, ProtoId<OrganCategoryPrototype> Category, OrganAttachmentOperationComponent? Component);

/// <summary>
///     Raised on something with <see cref="OrganAttachmentOperationComponent"/> to
///         get the organ categories which may be inserted, and into where.
/// </summary>
/// <param name="Categories"></param>
[ByRefEvent]
public record struct OrganAttachmentGetCategoriesEvent(HashSet<ProtoId<OrganCategoryPrototype>>? Categories = null)
{
    public void Add(ProtoId<OrganCategoryPrototype> category)
    {
        (Categories ??= []).Add(category);
    }
}

// Why cant i use parameter list on the type instead of dedicated constructor
// I will never know
[Serializable, NetSerializable]
public sealed partial class OrganAttachmentDoAfterEvent : DoAfterEvent
{
    public ProtoId<OrganCategoryPrototype> Category;

    /// <summary>
    ///     Entity that will contain this inserted organ.
    /// </summary>
    public NetEntity ContainerEntity;

    public OrganAttachmentDoAfterEvent(ProtoId<OrganCategoryPrototype> category, NetEntity containerEntity)
    {
        Category = category;
        ContainerEntity = containerEntity;
    }

    public override DoAfterEvent Clone() => this;
}

/// <summary>
///     Raised on something that isn't an organ being used on a <see cref="OrganAttachmentOperationComponent"/>, to ask
///         which organ categories it could be attached as there, best first, as an item made into a limb.
/// </summary>
/// <param name="Target">What it is being attached to.</param>
/// <param name="Categories">The categories <paramref name="Target"/> takes.</param>
/// <param name="Found">Filled with the categories it could be attached as.</param>
[ByRefEvent]
public record struct KsOrganAttachmentGetCategoryEvent(
    Entity<OrganAttachmentOperationComponent> Target,
    HashSet<ProtoId<OrganCategoryPrototype>> Categories,
    List<ProtoId<OrganCategoryPrototype>> Found);

/// <summary>
///     Raised on the server on something that isn't an organ once its attachment to <paramref name="Target"/> as
///         <paramref name="Category"/> has started, to make it one: its organ components then reach clients before it
///         goes in.
/// </summary>
[ByRefEvent]
public record struct KsOrganAttachmentStartedEvent(EntityUid Target, ProtoId<OrganCategoryPrototype> Category);

/// <summary>
///     Raised on the server on what was being attached when its attachment was cancelled.
/// </summary>
[ByRefEvent]
public record struct KsOrganAttachmentCancelledEvent;
