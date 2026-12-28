using Content.Shared.Atmos;

namespace Content.Shared._KS14.Fluidmos;

/// <content>
///     A mixture's fluid as <see cref="KsFluidEntry"/> rows for UIs.
/// </content>
public sealed partial class KsFluidmosPropertiesSystem
{
    /// <summary>
    ///     A mixture's fluid as UI entries, or null if it carries none worth showing.
    /// </summary>
    public KsFluidEntry[]? GetEntries(GasMixture mixture)
    {
        return GetEntries(mixture.Fluid, mixture.Pressure, mixture.Temperature);
    }

    /// <summary>
    ///     <see cref="GetEntries(GasMixture)"/> for fluid that no gas mixture holds.
    /// </summary>
    /// <param name="pressure">kPa, which sets where each reagent boils.</param>
    /// <param name="temperature">Kelvin, for whether a linked reagent is past its critical temperature.</param>
    public KsFluidEntry[]? GetEntries(KsFluidMixture? fluid, float pressure, float temperature)
    {
        if (fluid == null || fluid.IsEmpty)
            return null;

        var entries = new List<KsFluidEntry>(fluid.Count);
        foreach (var (key, amount) in fluid.Reagents)
        {
            TryGetProperties(key.Prototype, out var properties);
            var vaporUnits = amount.Vapor > 0f && properties is { MolesPerUnit: > 0f }
                ? amount.Vapor / properties.MolesPerUnit
                : 0f;

            var index = entries.FindIndex(entry => entry.Reagent == key.Prototype);
            if (index < 0)
            {
                entries.Add(new KsFluidEntry(
                    key.Prototype,
                    amount.Solid,
                    amount.Liquid,
                    vaporUnits,
                    properties is { Linked: true },
                    BoilingPointAt(properties, pressure),
                    properties is { Freezable: true } ? properties.MeltingPoint : float.NaN,
                    properties is { Linked: true } && temperature >= properties.CriticalTemperature));
                continue;
            }

            var existing = entries[index];
            entries[index] = existing with
            {
                Solid = existing.Solid + amount.Solid,
                Liquid = existing.Liquid + amount.Liquid,
                Vapor = existing.Vapor + vaporUnits,
            };
        }

        entries.RemoveAll(entry => entry.Solid < KsFluidEntry.MinUnits && entry.Liquid < KsFluidEntry.MinUnits &&
                                   entry.Vapor < KsFluidEntry.MinUnits);
        return entries.Count > 0 ? entries.ToArray() : null;
    }

    /// <summary>
    ///     Kelvin a reagent boils at, pure, at <paramref name="pressure"/> kPa, or NaN if it never boils.
    /// </summary>
    private static float BoilingPointAt(KsFluidReagentProperties? properties, float pressure)
    {
        if (properties is not { Volatile: true })
            return float.NaN;

        return KsPhaseMath.BoilingPointAt(properties.VaporizationEntropy, properties.BoilingPoint, pressure);
    }
}
