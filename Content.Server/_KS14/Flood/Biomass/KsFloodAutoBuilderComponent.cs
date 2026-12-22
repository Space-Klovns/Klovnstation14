using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Makes a form lay carpet by itself while no player controls it.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsFloodAutoBuildSystem))]
public sealed partial class KsFloodAutoBuilderComponent : Component
{
    /// <summary>
    /// When the form next lays carpet.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpread;

    /// <summary>
    /// The least time before a new form first lays carpet.
    /// </summary>
    [DataField]
    public TimeSpan MinFirstSpread = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The most time before a new form first lays carpet.
    /// </summary>
    [DataField]
    public TimeSpan MaxFirstSpread = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The time between two spreads.
    /// </summary>
    [DataField]
    public TimeSpan SpreadInterval = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How many tiles of carpet it lays with each spread.
    /// </summary>
    [DataField]
    public int SpreadTiles = 1;

    /// <summary>
    /// It lays no carpet while there are this many tiles of it within <see cref="CarpetRange"/>.
    /// </summary>
    [DataField]
    public int CarpetLimit = 10;

    /// <summary>
    /// How far around itself it looks for <see cref="CarpetLimit"/>, in tiles.
    /// </summary>
    [DataField]
    public float CarpetRange = 4f;
}
