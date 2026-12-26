using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Marks a seed whose patch may have room to grow. A seed that finds none loses it until something near its patch
/// makes room.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsFloodSpreadSystem))]
public sealed partial class KsFloodActiveSeedComponent : Component
{
    /// <summary>
    /// When the seed next spreads.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpread;
}
