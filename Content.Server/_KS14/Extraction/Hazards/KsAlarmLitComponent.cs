namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     On a light that some alarm holds in its own colour (<see cref="KsAlarmLightSystem"/>): what to give back once no
///         alarm holds it.
/// </summary>
[RegisterComponent, Access(typeof(KsAlarmLightSystem))]
public sealed partial class KsAlarmLitComponent : Component
{
    [ViewVariables]
    public Color OriginalColor;

    [ViewVariables]
    public float OriginalEnergy;

    /// <summary>
    ///     What holds the light, and how, in the order they last set it: the light shows the last. The light is
    ///         restored when this empties.
    /// </summary>
    [ViewVariables]
    public List<(EntityUid Holder, KsAlarmLightLook Look)> Holders = new();
}

/// <param name="EnergyFactor">Multiplies the light's own energy.</param>
public readonly record struct KsAlarmLightLook(Color Color, float EnergyFactor);
