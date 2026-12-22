using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Flood tissue that covers the floor. Carpet that a form or a growth laid is a seed, and spreads by itself.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodCarpetSystem))]
public sealed partial class KsFloodCarpetComponent : Component
{
    /// <summary>
    /// The carpet that this one spread from, and dies with. Null on a seed.
    /// </summary>
    [DataField]
    public EntityUid? Seed;

    /// <summary>
    /// When a seed next spreads.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpread;

    /// <summary>
    /// The least time between two spreads of a seed.
    /// </summary>
    [DataField]
    public TimeSpan MinSpreadInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The most time between two spreads of a seed.
    /// </summary>
    [DataField]
    public TimeSpan MaxSpreadInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How many tiles from itself a seed spreads, along each axis.
    /// </summary>
    [DataField]
    public int SpreadRadius = 3;
}
