using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Looks for a place to start the outbreak, and becomes the overseer there.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentPause, Access(typeof(KsSharedFloodScoutSystem))]
public sealed partial class KsFloodScoutComponent : Component
{
    /// <summary>
    /// When the overseer is placed for a scout without a player.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? AbandonAt;

    /// <summary>
    /// How long a scout can be without a player before the overseer is placed for it.
    /// </summary>
    [DataField]
    public TimeSpan AbandonDelay = TimeSpan.FromMinutes(1);

    /// <summary>
    /// When the overseer is placed for a scout that has not done it. Set once a player has it.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? PlaceBy;

    /// <summary>
    /// When placing the overseer for the scout may next be tried, after nowhere would do.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPlaceAttempt;

    /// <summary>
    /// How many times placing the overseer for the scout may find no fair place before any open floor will do.
    /// </summary>
    [DataField]
    public int LastResortAfter = 3;

    /// <summary>
    /// How many times placing the overseer for the scout has found no place.
    /// </summary>
    [DataField]
    public int FailedPlaceAttempts;

    /// <summary>
    /// How long a player has to place the overseer.
    /// </summary>
    [DataField]
    public TimeSpan PlaceTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long before <see cref="PlaceBy"/> the player is warned.
    /// </summary>
    [DataField]
    public TimeSpan PlaceWarningTime = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Whether the player has been warned.
    /// </summary>
    [DataField]
    public bool PlaceWarned;

    /// <summary>
    /// The outbreak spawner whose site settings say where this scout may place the overseer.
    /// </summary>
    [DataField]
    public EntProtoId SiteSpawner = "KsFloodScoutSpawner";

    /// <summary>
    /// The body the hive starts with once the scout places it.
    /// </summary>
    [DataField]
    public EntProtoId OverseerPrototype = "KsFloodOverseer";

    /// <summary>
    /// A scout cannot become the overseer with crew this close.
    /// </summary>
    [DataField]
    public float ExposureRange = 7f;

    /// <summary>
    /// A scout cannot become the overseer with crew this close and in sight.
    /// </summary>
    [DataField]
    public float ExposureSightRange = 13f;
}
