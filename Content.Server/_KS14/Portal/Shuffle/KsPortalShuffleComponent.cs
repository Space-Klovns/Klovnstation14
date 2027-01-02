using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Portal.Shuffle;

/// <summary>
///     Put on a map, has the links between that map's <see cref="KsShuffledDoorwayComponent"/> doorways change
///         every so often, only where nobody could notice (<see cref="KsPortalShuffleSystem"/>).
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class KsPortalShuffleComponent : Component
{
    /// <summary>
    ///     The least time from one change of the links to the next.
    /// </summary>
    [DataField]
    public TimeSpan MinInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     The most time from one change of the links to the next.
    /// </summary>
    [DataField]
    public TimeSpan MaxInterval = TimeSpan.FromSeconds(180);

    /// <summary>
    ///     How near, in tiles and ignoring walls, anyone's eye has to be to a doorway for its link to be left
    ///         alone. The default is past the corner of the widest view.
    /// </summary>
    /// <remarks>
    ///     Light carried through portals (off by default) can still show a change from further off.
    /// </remarks>
    [DataField]
    public float Margin = 16f;

    /// <summary>
    ///     An eye this near a doorway also counts as being at the linked one, which it may be in a moment.
    /// </summary>
    [DataField]
    public float CrossingLead = 2f;

    /// <summary>
    ///     When the links are next looked at.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    [Access(typeof(KsPortalShuffleSystem))]
    public TimeSpan NextShuffle;

    /// <summary>
    ///     Whether a link that can never be shuffled has been logged for this map.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    [Access(typeof(KsPortalShuffleSystem))]
    public bool WarnedOfUnpairableLink;
}
