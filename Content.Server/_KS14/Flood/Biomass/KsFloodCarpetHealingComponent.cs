using Content.Shared.FixedPoint;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// A body that heals while standing on carpet.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsFloodCarpetHealingSystem))]
public sealed partial class KsFloodCarpetHealingComponent : Component
{
    /// <summary>
    /// How much damage standing on carpet heals each <see cref="HealInterval"/>.
    /// </summary>
    [DataField]
    public FixedPoint2 CarpetHealing = 2.5;

    /// <summary>
    /// How often carpet heals.
    /// </summary>
    [DataField]
    public TimeSpan HealInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When carpet next heals this form.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextHeal;
}
