namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     What a flow is about to carry off: gas and unlinked vapor, and the liquid they sweep along. Heat capacities, and the
///         energies made of them, are in one unit throughout, whichever that is.
/// </summary>
public readonly record struct KsSweptLoad(
    float Moles,
    float GasHeatCapacity,
    float GasEnergy,
    float LiquidUnits,
    float LiquidHeatCapacity,
    float LiquidEnergy)
{
    public static KsSweptLoad operator +(KsSweptLoad first, KsSweptLoad second)
    {
        return new KsSweptLoad(first.Moles + second.Moles,
            first.GasHeatCapacity + second.GasHeatCapacity,
            first.GasEnergy + second.GasEnergy,
            first.LiquidUnits + second.LiquidUnits,
            first.LiquidHeatCapacity + second.LiquidHeatCapacity,
            first.LiquidEnergy + second.LiquidEnergy);
    }
}
