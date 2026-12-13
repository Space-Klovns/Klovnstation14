using Content.Shared.DoAfter;
using Content.Shared.Stacks;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Repair;

/// <summary>
///     An NPC that can be sent on a repair job (<see cref="KsNpcRepairCrewSystem"/>): it walks to each act the job asks
///         for in turn (throwing a relay switch back on, closing an APC breaker, mending a cut high-voltage lead with cable
///         it carries) and does it as a do-after. What the job is, and which act comes next, is for whoever sent it to
///         answer (<see cref="KsNpcRepairGetNextStepEvent"/>). Opt-in: nothing without it repairs.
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
    public float WalkRange = 1.5f;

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
    ///     The act in progress, and how it is going; read by <c>KsRepairStepOperator</c>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public KsRepairStepKind? ActiveKind;

    [ViewVariables(VVAccess.ReadOnly)]
    public DoAfterId? StepDoAfter;

    [ViewVariables(VVAccess.ReadOnly)]
    public KsRepairStepState StepState;

    /// <summary>
    ///     How many containers deep the cable is looked for in what the NPC carries: a coil in a pouch in a vest is two.
    /// </summary>
    [DataField]
    public int CableSearchDepth = 3;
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
