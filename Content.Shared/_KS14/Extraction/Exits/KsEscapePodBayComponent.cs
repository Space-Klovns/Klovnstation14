using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Makes an extraction point a facility escape pod bay: it launches no one while it has no power. The bay is a power
///         load of its raid map's bus (<c>KsPowerBusLoad</c>), so on a map with the district grid it follows its own
///         district's strip and the district's strip-less neighbours follow the core, with no lookup of ours. Only
///         settings: the bay's lines and sounds, which the client reads from the prototype as the server does. The pod
///         its contractors board is the point's <see cref="KsExtractionPodComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsEscapePodBaySystem))]
public sealed partial class KsEscapePodBayComponent : Component
{
    /// <summary>
    ///     What the bay says to someone who uses it unpowered, and what a use refused for it shows on examine.
    /// </summary>
    [DataField]
    public LocId NoPowerMessage = "ks-escape-pod-bay-no-power";

    [DataField]
    public SoundSpecifier? NoPowerSound;

    /// <summary>
    ///     What the bay says, and plays, to everyone near when its power returns.
    /// </summary>
    [DataField]
    public LocId PowerRestoredMessage = "ks-escape-pod-bay-power-restored";

    [DataField]
    public SoundSpecifier? PowerRestoredSound;

    /// <summary>
    ///     What the bay says, and plays, to everyone near when its power goes.
    /// </summary>
    [DataField]
    public LocId PowerLostMessage = "ks-escape-pod-bay-power-lost";

    [DataField]
    public SoundSpecifier? PowerLostSound;

    /// <summary>
    ///     Whether the bay says the sector's power going and returning. One bay of a room of several keeps it, so the
    ///         room speaks once.
    /// </summary>
    [DataField]
    public bool Announces = true;

    /// <summary>
    ///     Whether the bay is spent by sending a pod off: it then refuses everyone, and its cradle is empty.
    /// </summary>
    [DataField]
    public bool SingleUse = true;

    /// <summary>
    ///     What the bay says to someone who uses it once its pod is gone.
    /// </summary>
    [DataField]
    public LocId SpentMessage = "ks-escape-pod-bay-spent";

    /// <summary>
    ///     The bay has sent its pod off. Not saved: a map is never saved mid-raid with a launched pod.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public bool Spent;
}

/// <summary>
///     What an escape pod bay's look follows: <see cref="KsEscapePodBayComponent.Spent"/>.
/// </summary>
[Serializable, NetSerializable]
public enum KsEscapePodBayVisuals : byte
{
    Spent,
}
