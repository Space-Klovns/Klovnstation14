namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     On a light that some alarm has turned red: what to give back once no alarm holds it.
/// </summary>
[RegisterComponent, Access(typeof(KsTripwireSystem))]
public sealed partial class KsAlarmLitComponent : Component
{
    [ViewVariables]
    public Color OriginalColor;

    [ViewVariables]
    public float OriginalEnergy;

    /// <summary>
    ///     The tripwires holding the light red. It is restored when this empties.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Alarms = new();
}
