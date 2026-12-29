using Content.Shared._KS14.Fluidmos;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     One reagent a phase step or wall exchange is working on: <see cref="KsLiquidMixtureSystem.Gather"/> fills in what
///         it holds, and <see cref="KsLiquidMixtureSystem.ComputeActivities"/> the rest.
/// </summary>
public struct KsPhaseEntry(KsFluidReagentKey key, KsFluidReagentProperties properties, KsFluidAmount amount)
{
    public readonly KsFluidReagentKey Key = key;
    public readonly KsFluidReagentProperties Properties = properties;
    public KsFluidAmount Amount = amount;

    /// <summary>
    ///     Its activity in its liquid: Raoult's mole fraction, times its activity coefficient.
    /// </summary>
    public float Activity;

    /// <summary>
    ///     Its activity coefficient as <see cref="KsLiquidMixtureSystem.EffectiveMeltingPoint"/> counts it.
    /// </summary>
    public float FreezingGamma;

    /// <summary>
    ///     Moles of liquid in the phase it would dissolve in, its own included.
    /// </summary>
    public float PhaseMoles;
}
