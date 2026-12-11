using Content.Shared.Damage.Prototypes;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Tools;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Klovnmed.WoundTending;

/// <summary>
///     Lets wounds on this entity be tended with tools while <see cref="Enabled"/>, such as while an incision is open.
///         Each use heals the first of <see cref="Entries"/> the tool can tend and that has damage, and keeps going
///         until there is nothing left it can tend.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsWoundTendingSystem))]
public sealed partial class KsWoundTendingComponent : Component
{
    /// <seealso cref="KsWoundTendingSystem.SetEnabled"/>
    [DataField, AutoNetworkedField]
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Enabled;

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
    ///     The tool quality needed to tend <see cref="Group"/>.
    /// </summary>
    [DataField(required: true)]
    public ProtoId<ToolQualityPrototype> Quality;

    /// <summary>
    ///     How much of <see cref="Group"/> each step heals.
    /// </summary>
    [DataField]
    public FixedPoint2 Amount = 5;

    /// <summary>
    ///     <see cref="Group"/> is only tended while its damage is above this.
    /// </summary>
    [DataField]
    public FixedPoint2 Threshold = FixedPoint2.Zero;
}

[Serializable, NetSerializable]
public sealed partial class KsWoundTendingDoAfterEvent : DoAfterEvent
{
    /// <summary>
    ///     Index into <see cref="KsWoundTendingComponent.Entries"/> being tended.
    ///         Moves on to the next one as the do-after repeats.
    /// </summary>
    public int Entry;

    public KsWoundTendingDoAfterEvent(int entry)
    {
        Entry = entry;
    }

    public override DoAfterEvent Clone() => new KsWoundTendingDoAfterEvent(Entry);
}
