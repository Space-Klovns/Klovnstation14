using Content.Shared._KS14.McqDialogue;
using Content.Shared._KS14.OreWell;
using Content.Shared.DoAfter;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.OreVent;

/// <summary>
///     Should have <see cref="Buckle.Components.StrapComponent"/>, for the drone.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState(fieldDeltas: true)]
[AutoGenerateComponentPause]
[Access(typeof(OreVentSystem))]
public sealed partial class OreVentComponent : Component
{
    /// <summary>
    ///     Whether an ore well is on this vent, and it will
    ///         produce boulders.
    /// </summary>
    [DataField, AutoNetworkedField]
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Tapped = false;

    /// <summary>
    ///     Is the area around the vent being cleared?
    /// </summary>
    [DataField, AutoNetworkedField]
    [ViewVariables(VVAccess.ReadOnly)]
    public bool DoingClearing = false;

    /// <summary>
    ///     Is this vent in the process of being tapped?
    /// </summary>
    [DataField, AutoNetworkedField]
    [ViewVariables(VVAccess.ReadWrite)]
    public bool BeingTapped = false;

    /// <summary>
    ///     How many times the area surrounding this will be cleared.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public int ClearingIterations = 3;

    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public int ClearRadius = 6;

    /// <summary>
    ///     Played on each clearing iteration that destroyed any rock.
    /// </summary>
    [DataField]
    public SoundSpecifier? ClearingSound = new SoundPathSpecifier("/Audio/Effects/break_stone.ogg");

    /// <summary>
    ///     Played when tapping fails and the vent closes back up.
    /// </summary>
    [DataField]
    public SoundSpecifier? TappingFailedSound = new SoundPathSpecifier("/Audio/_KS14/Effects/rock_break.ogg");

    /// <summary>
    ///     Played when the vent is tapped.
    /// </summary>
    [DataField]
    public SoundSpecifier? TappedSound = new SoundPathSpecifier("/Audio/_KS14/Effects/node_victory.ogg", AudioParams.Default.WithVolume(-8f));

    /// <summary>
    ///     Chance, from 0 to 1, that each piece of rock cleared leaves rubble behind.
    /// </summary>
    [DataField]
    public float RockRubbleChance = 0.15f;

    /// <summary>
    ///     Chance, from 0 to 1, that each clear floor tile gets rubble on each clearing iteration.
    /// </summary>
    [DataField]
    public float FloorRubbleChance = 0.1f;

    [DataField]
    public EntProtoId RubbleProto = "KsRubble";

    /// <summary>
    ///     The question asked on scanning a discovered vent, before the clearing starts, as tgstation asks. It stays
    ///         open only while the asker holds the scanner they scanned with.
    /// </summary>
    [DataField]
    public McqDialogueSettings ExcavateDialogue = new()
    {
        Title = "ks-specific-orevent-excavate-title",
        Prompt = "ks-specific-orevent-excavate-prompt",
        HeldItemWhitelist = new EntityWhitelist { Components = ["KsDiscoveringScanner"] },
    };

    /// <summary>
    ///     Entity spawned during the process of tapping, and deleted
    ///         when no longer tapping.
    /// </summary>
    [DataField(required: true)]
    [ViewVariables(VVAccess.ReadWrite)]
    public EntProtoId TappingProcessEntityProto;

    [DataField]
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? TappingProcessEntityUid = null;

    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public EntProtoId? DroneEntityProto = null;

    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public EntityUid? DroneEntityUid = null;

    /// <summary>
    ///     Duration of do-after to start extraction.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public TimeSpan PreExtractionDuration = TimeSpan.Zero;

    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public TimeSpan ClearingDuration = TimeSpan.Zero;

    /// <summary>
    ///     How long it takes to finish extraction.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public TimeSpan ExtractionDuration = TimeSpan.Zero;

    /// <summary>
    ///     Game-time when tapping will be finished.
    ///         If this vent is not being tapped, then
    ///         this value is undefined.
    /// </summary>
    [DataField, AutoNetworkedField]
    [AutoPausedField]
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan TappingFinishedTime = TimeSpan.MinValue;

    /// <summary>
    ///     Ore well setting to be applied when this gets tapped.
    /// </summary>
    [DataField(required: true)]
    [ViewVariables(VVAccess.ReadWrite)]
    public ProtoId<OreWellSettingPrototype> OreWellSettingId;
}

/// <summary>
///     Added to orevents that are clearing.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(OreVentSystem))]
public sealed partial class ActiveClearingOreVentComponent : Component
{
    [AutoNetworkedField, DataField]
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan IterationDelay = TimeSpan.Zero;

    [DataField]
    [AutoNetworkedField, AutoPausedField]
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan NextIteration = TimeSpan.MinValue;

    [DataField]
    [ViewVariables(VVAccess.ReadOnly)]
    public int Iteration = 0;
}

[Serializable, NetSerializable]
public enum OreVentVisuals
{
    /// <summary>
    ///     Boolean
    /// </summary>
    Tapped
}

[Serializable, NetSerializable]
public sealed partial class OreVentPreExtractionDoAfterEvent : DoAfterEvent
{
    public override DoAfterEvent Clone() => this;
}

/// <summary>
///     Doafter for the tapping process.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class OreVentTappingDoAfterEvent : DoAfterEvent
{
    public override DoAfterEvent Clone() => this;
}
