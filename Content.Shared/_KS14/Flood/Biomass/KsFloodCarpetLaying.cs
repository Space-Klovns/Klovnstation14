namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// How something lays carpet around itself from time to time.
/// </summary>
[DataDefinition]
public sealed partial class KsFloodCarpetLaying
{
    /// <summary>
    /// The time between two lays.
    /// </summary>
    [DataField(required: true)]
    public TimeSpan Interval;

    /// <summary>
    /// How many tiles of carpet each lay adds.
    /// </summary>
    [DataField]
    public int Tiles = 1;

    /// <summary>
    /// No carpet is laid while there are this many tiles of it within <see cref="Range"/>.
    /// </summary>
    [DataField(required: true)]
    public int Limit;

    /// <summary>
    /// How far around the layer it looks for <see cref="Limit"/>, in tiles.
    /// </summary>
    [DataField]
    public float Range = 4f;
}
