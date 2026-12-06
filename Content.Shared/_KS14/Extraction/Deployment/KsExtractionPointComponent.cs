using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     Stands on a raid map and takes whoever holds on to it for <see cref="ExtractDelay"/> back to a return point,
///         while the raid is open. Whether it is live is networked, so a client predicts it starting or refusing.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedKsExtractionPointSystem))]
public sealed partial class KsExtractionPointComponent : Component
{
    [DataField]
    public TimeSpan ExtractDelay = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     Played to everyone near when someone takes hold and the point locks on.
    /// </summary>
    [DataField]
    public SoundSpecifier? ChargeSound;

    /// <summary>
    ///     Played when the point is dead and refuses someone.
    /// </summary>
    [DataField]
    public SoundSpecifier? RefuseSound;

    /// <summary>
    ///     The raid it stands in is open, as the server last saw it.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public bool Live;
}
