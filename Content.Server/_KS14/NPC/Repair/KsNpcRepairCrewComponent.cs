using Content.Shared.DoAfter;
using Content.Shared.Stacks;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Repair;

/// <summary>
///     An NPC that puts a raid district's power back when it goes dark (<see cref="KsNpcRepairCrewSystem"/>): the nearest
///         one on the raid map is sent to the district's strip, where it throws the relay switch, closes the APC breaker and
///         mends a cut high-voltage lead with cable it carries, each act a do-after. Opt-in: nothing without it repairs.
/// </summary>
[RegisterComponent, Access(typeof(KsNpcRepairCrewSystem), Other = AccessPermissions.Read)]
public sealed partial class KsNpcRepairCrewComponent : Component
{
    /// <summary>
    ///     How long throwing a strip's relay switch back on takes.
    /// </summary>
    [DataField]
    public TimeSpan SwitchDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>
    ///     How long closing the strip's APC breaker takes.
    /// </summary>
    [DataField]
    public TimeSpan BreakerDelay = TimeSpan.FromSeconds(2.5);

    /// <summary>
    ///     How long mending the cut lead takes.
    /// </summary>
    [DataField]
    public TimeSpan MendDelay = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     The stack the NPC mends with, found anywhere it carries (hands, worn, or inside what it wears).
    /// </summary>
    [DataField]
    public ProtoId<StackPrototype> CableStack = "CableHV";

    /// <summary>
    ///     Metres: how close the NPC must be to what it works on to begin.
    /// </summary>
    [DataField]
    public float ReachRange = 1.8f;

    /// <summary>
    ///     Metres: how close it walks to what it works on. Less than <see cref="ReachRange"/>, so it arrives in reach.
    /// </summary>
    [DataField]
    public float WalkRange = 1.2f;

    /// <summary>
    ///     Heard at the start of every act, where the NPC is.
    /// </summary>
    [DataField]
    public SoundSpecifier? WorkSound = new SoundPathSpecifier("/Audio/Items/screwdriver.ogg");

    /// <summary>
    ///     Heard when the lead is mended.
    /// </summary>
    [DataField]
    public SoundSpecifier? MendSound = new SoundPathSpecifier("/Audio/Items/deconstruct.ogg");

    /// <summary>
    ///     The raid map and district the NPC was sent to; null without a job.
    /// </summary>
    [ViewVariables]
    public EntityUid? JobRaidMap;

    [ViewVariables]
    public int? JobDistrict;

    /// <summary>
    ///     The act in progress, and how it is going; read by <c>KsRepairStepOperator</c>.
    /// </summary>
    [ViewVariables]
    public KsRepairStepKind? ActiveKind;

    [ViewVariables]
    public DoAfterId? StepDoAfter;

    [ViewVariables]
    public KsRepairStepState StepState;
}

/// <summary>
///     The acts of a repair, in the order the NPC does them.
/// </summary>
public enum KsRepairStepKind : byte
{
    Switch,
    Breaker,
    Mend,
}

/// <summary>
///     How the act an NPC began is going.
/// </summary>
public enum KsRepairStepState : byte
{
    None,
    Running,
    Done,
    Broken,
}

/// <summary>
///     The next thing a crew member has to do: what kind, on what, and where to stand to do it.
/// </summary>
public readonly record struct KsRepairStep(KsRepairStepKind Kind, EntityUid Target, EntityCoordinates Coordinates);
