using Content.Shared.Damage.Prototypes;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Tools;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Klovnmed.WoundTending;

/// <summary>
///     Lets wounds on this entity be tended with tools while <see cref="Enabled"/>: while its construction graph is on
///         one of <see cref="Nodes"/>, such as while a surgical incision is open.
///         Each use heals the first of <see cref="Entries"/> the tool can tend that has damage, and keeps going until
///         there is nothing left it can tend.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsWoundTendingSystem))]
public sealed partial class KsWoundTendingComponent : Component
{
    /// <summary>
    ///     Construction nodes on which the wound is open. Transient nodes, which go straight back to one of these,
    ///         need no entry.
    /// </summary>
    [DataField]
    public HashSet<string> Nodes = new();

    /// <summary>
    ///     Whether wounds can be tended now. Only the server knows the construction node, so it mirrors it here.
    /// </summary>
    /// <seealso cref="KsWoundTendingSystem.OnNodeChanged"/>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool Enabled;

    /// <summary>
    ///     The entry picked from the surgery menu, as a surgery step is: examining the patient shows the tool it takes,
    ///         and that tool, or one that stands in for it, used on the patient tends it.
    /// </summary>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public int? SelectedEntry;

    /// <summary>
    ///     What can be tended, in the order it's tended in.
    /// </summary>
    [DataField(required: true)]
    public List<KsWoundTendingEntry> Entries = new();

    /// <summary>
    ///     How long each step takes, before the tool's speed.
    /// </summary>
    [DataField]
    public TimeSpan Delay = TimeSpan.FromSeconds(3);
}

[DataDefinition]
public sealed partial class KsWoundTendingEntry
{
    [DataField(required: true)]
    public ProtoId<DamageGroupPrototype> Group;

    /// <summary>
    ///     Only these types of <see cref="Group"/> are tended, or all of them if null.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<DamageTypePrototype>>? Types;

    /// <summary>
    ///     The tool quality made for tending this. A tool with it tends by being used on the patient.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ToolQualityPrototype> Quality;

    /// <summary>
    ///     Qualities that can stand in for <see cref="Quality"/>, and how many times longer they take. A tool with only
    ///         a substitute tends through the verb, so using it on the patient is left to whatever it's made for
    ///         (wirecutters still amputate).
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<ToolQualityPrototype>, float> Substitutes = new();

    /// <summary>
    ///     How much of it each step heals.
    /// </summary>
    [DataField]
    public FixedPoint2 Amount = 5;

    /// <summary>
    ///     It's only tended while its damage is above this.
    /// </summary>
    [DataField]
    public FixedPoint2 Threshold = FixedPoint2.Zero;

    /// <summary>
    ///     What the surgery menu calls tending it. Without one, it isn't offered there.
    /// </summary>
    [DataField]
    public LocId? MenuLabel;

    /// <summary>
    ///     What the surgery menu shows for tending it, as the health analyzer's icon for its group. Without one, the
    ///         icon of <see cref="Quality"/> is shown, else a tool with it.
    /// </summary>
    [DataField]
    public SpriteSpecifier? MenuIcon;
}

[Serializable, NetSerializable]
public sealed partial class KsWoundTendingDoAfterEvent : DoAfterEvent
{
    /// <summary>
    ///     Index into <see cref="KsWoundTendingComponent.Entries"/> being tended.
    ///         Moves on to the next one as the do-after repeats.
    /// </summary>
    public int Entry;

    /// <summary>
    ///     How many times longer than <see cref="KsWoundTendingComponent.Delay"/> each step of this tending takes.
    ///         A repeat only goes on at the same speed.
    /// </summary>
    public float DelayMultiplier;

    public KsWoundTendingDoAfterEvent(int entry, float delayMultiplier)
    {
        Entry = entry;
        DelayMultiplier = delayMultiplier;
    }

    public override DoAfterEvent Clone() => new KsWoundTendingDoAfterEvent(Entry, DelayMultiplier);
}
