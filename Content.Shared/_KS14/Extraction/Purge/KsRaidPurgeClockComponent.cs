using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Purge;

/// <summary>
///     On a raid map whose rule presents its purge: when the purge comes and how it is led up to, for every client with
///         an entity on the map (the map is the root of everything on it). Kept in step with the rule by the server;
///         raid maps are never saved, so none of this is a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedRaidPurgeSystem))]
public sealed partial class KsRaidPurgeClockComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public ProtoId<KsRaidPurgeSequencePrototype> Sequence;

    /// <summary>
    ///     When the purge begins. Not an <c>AutoPausedField</c>: it is the rule's time, not this map's. The rule entity is
    ///         never paused and purges at this time whether the map is paused or not.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public TimeSpan EndTime;

    /// <summary>
    ///     The purge has begun.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public bool Purging;

    /// <summary>
    ///     Where the purge starts from: the middle of the facility (its core's, if it has one), on its grid.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public EntityCoordinates Origin;

    /// <summary>
    ///     How far the pulse's front goes before it has covered the facility: from <see cref="Origin"/> to the far corner
    ///         of its grid. Once there, everything on the map is in it, however far out.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public float Reach;
}
