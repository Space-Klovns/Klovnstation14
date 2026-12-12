namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     Gives a toll gate a lamp that shows whether the contractors near it can pay (<c>KsExtractionTollLampState</c>).
///         The gate gets a sensor fixture of <see cref="Radius"/> that follows the contractors in reach.
/// </summary>
[RegisterComponent, Access(typeof(KsExtractionTollLampSystem))]
public sealed partial class KsExtractionTollLampComponent : Component
{
    public const string FixtureId = "tollLamp";

    /// <summary>
    ///     How far, in tiles, a contractor counts as nearby.
    /// </summary>
    [DataField]
    public float Radius = 4f;

    /// <summary>
    ///     The contractors inside the sensor now.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Nearby = new();
}
