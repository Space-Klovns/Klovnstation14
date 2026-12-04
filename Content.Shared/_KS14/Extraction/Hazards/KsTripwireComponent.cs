using Content.Shared.DoAfter;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Tools;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Hazards;

/// <summary>
///     A post that shines a beam across a passage, fed by the raid's power bus. A mob that crosses the beam (the
///         <see cref="BeamFixtureId"/> fixture) sounds the alarm: a klaxon, a disturbance the NPCs hear, and the bus lights
///         nearby turned red for a while. Cutting the post with wirecutters, or having no power, switches the beam off.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedKsTripwireSystem))]
public sealed partial class KsTripwireComponent : Component
{
    public const string BeamFixtureId = "beam";

    /// <summary>
    ///     Tiles the beam crosses, the post's own included, along the post's facing. The beam fixture in YAML and the
    ///         laser sight's length must match it; placement only uses passages exactly this wide.
    /// </summary>
    [DataField]
    public int Length = 3;

    /// <summary>
    ///     Mobs of these factions cross the beam freely.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> ExemptFactions = new();

    /// <summary>
    ///     Whether it was cut: the beam is off for good.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public bool Cut;

    [DataField]
    public TimeSpan CutDelay = TimeSpan.FromSeconds(3);

    [DataField]
    public ProtoId<ToolQualityPrototype> CutQuality = "Cutting";

    /// <summary>
    ///     How long the alarm sounds, after which the post is armed again.
    /// </summary>
    [DataField]
    public TimeSpan AlarmDuration = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     How far the NPCs hear the tripping, in tiles.
    /// </summary>
    [DataField]
    public float DisturbanceRange = 20f;

    /// <summary>
    ///     How far from the post the bus lights turn red, in tiles.
    /// </summary>
    [DataField]
    public float LightRange = 12f;

    [DataField]
    public Color AlarmColor = Color.FromHex("#ff2020");

    /// <summary>
    ///     What a reddened light's energy is multiplied by.
    /// </summary>
    [DataField]
    public float AlarmEnergyFactor = 1.6f;

    [DataField]
    public SoundSpecifier? TripSound = new SoundPathSpecifier("/Audio/Machines/alarm.ogg");

    [DataField]
    public SoundSpecifier? CutSound = new SoundPathSpecifier("/Audio/Items/wirecutter.ogg");

    [DataField]
    public LocId ExamineCut = "ks-tripwire-examine-cut";
}

[Serializable, NetSerializable]
public sealed partial class KsTripwireCutDoAfterEvent : SimpleDoAfterEvent;
