namespace Content.Server._KS14.Avaria;

/// <summary>Scales the volume of each breath, including gas drawn from internals.</summary>
[RegisterComponent]
public sealed partial class KsAirConsumptionComponent : Component
{
    [DataField] public float Multiplier = 2f;
}
