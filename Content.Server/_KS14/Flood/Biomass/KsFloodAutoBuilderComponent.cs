using Content.Shared._KS14.Flood.Biomass;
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
    public TimeSpan NextLay;

    /// <summary>
    /// The least time before a new form first lays carpet.
    /// </summary>
    [DataField]
    public TimeSpan MinFirstLay = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The most time before a new form first lays carpet.
    /// </summary>
    [DataField]
    public TimeSpan MaxFirstLay = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How it lays carpet after that.
    /// </summary>
    [DataField(required: true)]
    public KsFloodCarpetLaying CarpetLaying = default!;
}
