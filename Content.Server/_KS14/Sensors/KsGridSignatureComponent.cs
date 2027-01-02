namespace Content.Server._KS14.Sensors;

/// <summary>
///     On a grid with exposed hull: its summed signatures, recomputed only when its skin changes.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsSensorIntelSystem))]
public sealed partial class KsGridSignatureComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public float Thermal;

    [ViewVariables(VVAccess.ReadOnly)]
    public float Radar;
}
