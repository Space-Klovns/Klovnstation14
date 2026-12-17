using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     Stands on a raid map and takes whoever holds on to it for <see cref="ExtractDelay"/> back to a return point,
///         while the raid is open. Whether it is live is networked, so a client predicts it starting or refusing.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsSharedExtractionPointSystem))]
public sealed partial class KsExtractionPointComponent : Component
{
    [DataField]
    public TimeSpan ExtractDelay = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     How far the user may step from the point while it locks on; null for any distance.
    /// </summary>
    [DataField]
    public float? DistanceThreshold = 1.5f;

    /// <summary>
    ///     Played to everyone near when someone takes hold and the point locks on.
    /// </summary>
    [DataField]
    public SoundSpecifier? ChargeSound;

    /// <summary>
    ///     Played to the user when the point refuses them, unless its kind gives a sound of its own.
    /// </summary>
    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     Shown to someone who uses the point while its raid is not open.
    /// </summary>
    [DataField]
    public LocId DeadMessage = "ks-extraction-beacon-dead";

    /// <summary>
    ///     Shown to everyone near when the point locks on to someone; takes <c>$user</c>.
    /// </summary>
    [DataField]
    public LocId ChargingMessage = "ks-extraction-beacon-charging";

    /// <summary>
    ///     The point's examine line; takes <c>$live</c>, whether its raid is open.
    /// </summary>
    [DataField]
    public LocId ExamineMessage = "ks-extraction-beacon-examine";

    /// <summary>
    ///     The raid it stands in is open, as the server last saw it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public bool Live;

    /// <summary>
    ///     Done for good (an escape pod bay whose pod has gone): never live again, whatever its raid does.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Retired;
}

/// <summary>
///     What an extraction point's sprite follows.
/// </summary>
[Serializable, NetSerializable]
public enum KsExtractionPointVisuals : byte
{
    /// <summary>
    ///     Whether the raid the point stands in is open (<see cref="KsExtractionPointComponent.Live"/>).
    /// </summary>
    Live,
}
