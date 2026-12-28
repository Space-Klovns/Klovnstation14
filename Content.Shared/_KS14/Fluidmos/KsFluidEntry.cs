using Content.Shared.Atmos;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     One reagent a mixture carries, for UIs: every data variant (blood of different DNA, say) summed, in units. Made by
///         <see cref="KsFluidmosPropertiesSystem.GetEntries(GasMixture)"/>.
/// </summary>
/// <param name="Linked">
///     Whether it evaporates into its own atmos gas rather than into vapor, so that its vapor shows with the gases and it
///         has none of its own.
/// </param>
/// <param name="BoilingPoint">
///     Kelvin it boils at, pure, at the mixture's pressure, or NaN if it never boils.
/// </param>
/// <param name="MeltingPoint">Kelvin it melts at, or NaN if it never freezes.</param>
/// <param name="Supercritical">
///     Whether it is linked and past its gas's critical temperature, so it can't be liquid at any pressure.
/// </param>
[Serializable, NetSerializable]
public readonly record struct KsFluidEntry(
    ProtoId<ReagentPrototype> Reagent,
    float Solid,
    float Liquid,
    float Vapor,
    bool Linked,
    float BoilingPoint = float.NaN,
    float MeltingPoint = float.NaN,
    bool Supercritical = false)
{
    /// <summary>
    ///     Everything of it the mixture carries, in units, whatever its phase.
    /// </summary>
    public float Total => Solid + Liquid + Vapor;

    /// <summary>
    ///     Amounts below this are left out, as gas analyzers leave out trace gases.
    /// </summary>
    public const float MinUnits = 0.01f;
}
