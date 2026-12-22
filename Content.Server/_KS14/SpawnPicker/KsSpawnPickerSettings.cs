using Content.Shared.Access;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.SpawnPicker;

/// <summary>
/// The numbers <see cref="KsSpawnPickerSystem"/> judges places with.
/// </summary>
[DataDefinition]
public sealed partial class KsSpawnPickerSettings
{
    /// <summary>
    /// How far a place has to be from the nearest crew member, in tiles.
    /// </summary>
    [DataField]
    public float MinCrewDistance = 15f;

    /// <summary>
    /// What <see cref="MinCrewDistance"/> drops to when nothing is that far.
    /// </summary>
    [DataField]
    public float FallbackCrewDistance = 7f;

    /// <summary>
    /// Crew within this range must not be able to see the place.
    /// </summary>
    [DataField]
    public float SightRange = 20f;

    /// <summary>
    /// Being further from crew than this is no better.
    /// </summary>
    [DataField]
    public float IdealCrewDistance = 35f;

    /// <summary>
    /// Crew within this range make a place less quiet.
    /// </summary>
    [DataField]
    public float QuietRange = 25f;

    /// <summary>
    /// How many floor tiles are sampled, besides the suggestions and the vents.
    /// </summary>
    [DataField]
    public int RandomCandidates = 200;

    /// <summary>
    /// The pick is made among this many of the best places.
    /// </summary>
    [DataField]
    public int TopChoices = 8;

    /// <summary>
    /// How far apart those places are at least.
    /// </summary>
    [DataField]
    public float ChoiceSpacing = 10f;

    [DataField]
    public float SuggestionRange = 3f;

    [DataField]
    public float VentRange = 5f;

    /// <summary>
    /// A door makes what is behind it secure if every one of its access lists asks for one of these.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<AccessLevelPrototype>> SecureAccess = new()
    {
        "Armory", "Brig", "Security", "HeadOfSecurity", "Detective", "Command", "Captain",
    };

    [DataField]
    public float DistanceWeight = 1f;

    [DataField]
    public float QuietWeight = 1f;

    [DataField]
    public float RoomWeight = 0.5f;

    [DataField]
    public float VentWeight = 0.5f;

    [DataField]
    public float SuggestionWeight = 1f;

    /// <summary>
    /// How long a caller waits before trying again when no place was found.
    /// </summary>
    [DataField]
    public TimeSpan RetryInterval = TimeSpan.FromSeconds(5);
}
