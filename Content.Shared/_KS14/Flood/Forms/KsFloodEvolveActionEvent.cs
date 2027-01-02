using Robust.Shared.Audio;
using Content.Shared._KS14.Flood;
using Content.Shared.Actions;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Replaces the performer's body with another form.
/// </summary>
public sealed partial class KsFloodEvolveActionEvent : InstantActionEvent
{
    /// <summary>
    /// The form to evolve into.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>
    /// The infestation stage the hive must have reached.
    /// </summary>
    [DataField]
    public int MinimumStage;

    /// <summary>
    /// Whether the performer must stand on carpet.
    /// </summary>
    [DataField]
    public bool NeedsCarpet;

    /// <summary>
    /// Whether this takes leadership of the hive, which must be free.
    /// </summary>
    [DataField]
    public bool NeedsLeadership;

    /// <summary>
    /// Heard where the old body splits into the new form.
    /// </summary>
    [DataField]
    public SoundSpecifier Sound = KsFloodSounds.Collection("KsFloodEvolve");
}
