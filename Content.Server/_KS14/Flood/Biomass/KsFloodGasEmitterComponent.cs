using Content.Shared.Atmos;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Gives off gases into the air of its tile from time to time.
/// </summary>
[RegisterComponent]
[Access(typeof(KsFloodGasEmitterSystem))]
public sealed partial class KsFloodGasEmitterComponent : Component
{
    /// <summary>
    /// The gases it gives off, each on its own timer.
    /// </summary>
    [DataField(required: true)]
    public List<KsFloodGasEmission> Emissions = new();

    /// <summary>
    /// Nothing is given off into air at this pressure or above, in kPa. Unlimited if null.
    /// </summary>
    [DataField]
    public float? MaxPressure;
}

/// <summary>
/// One gas that a <see cref="KsFloodGasEmitterComponent"/> gives off.
/// </summary>
[DataDefinition]
public sealed partial class KsFloodGasEmission
{
    /// <summary>
    /// The gas.
    /// </summary>
    [DataField(required: true)]
    public Gas Gas;

    /// <summary>
    /// How much of it is given off at a time.
    /// </summary>
    [DataField(required: true)]
    public float Moles;

    /// <summary>
    /// The time between two releases.
    /// </summary>
    [DataField(required: true)]
    public TimeSpan Interval;

    /// <summary>
    /// When it is next released.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan Next;
}
