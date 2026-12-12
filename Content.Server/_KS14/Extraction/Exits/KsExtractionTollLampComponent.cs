using Content.Shared._KS14.Extraction.Exits;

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
    ///     How far, in tiles, a contractor counts as nearby. Read once, when the sensor is made at map init, so not
    ///         writable in VV.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public float Radius = 4f;

    /// <summary>
    ///     The colour of the gate's light for each lamp state. A state without one leaves the light as it is. Keep it the
    ///         same as the lamp layer's colours in the sprite's visualizer.
    /// </summary>
    [DataField]
    public Dictionary<KsExtractionTollLampState, Color> Colors = new();

    /// <summary>
    ///     The contractors inside the sensor now.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Nearby = new();
}
