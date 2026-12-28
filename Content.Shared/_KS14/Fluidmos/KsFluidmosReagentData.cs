using Content.Shared._KS14.Fluidmos.Mixing;
using Content.Shared.Atmos;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     A reagent's optional Fluidmos block. Every field has a default derived from the reagent itself, so only reagents
///         whose behaviour matters set one.
/// </summary>
[DataDefinition]
public sealed partial class KsFluidmosReagentData
{
    /// <summary>
    ///     Molar mass, in g/mol. A reagent with a linked <see cref="Gas"/> takes its gas's and must not set this; anything
    ///         else defaults to <see cref="KsFluidmos.DefaultMolarMass"/>.
    /// </summary>
    [DataField]
    public float? MolarMass;

    /// <summary>
    ///     Latent heat of vaporisation, in joules per unit, on the game's specific-heat scale. Defaults to
    ///         <see cref="KsPhaseMath.DefaultLatentHeat"/>.
    /// </summary>
    /// <remarks>
    ///     <para>This is an offset measured from 0 K, not the heat moved at the boiling point. Both
    ///         <see cref="KsPhaseMath.TemperatureAfter"/> and <c>BoilTileEffect</c> keep energy as <c>C T</c> on each side,
    ///         with the vapor carrying its own heat capacity, so the energy a phase change effectively moves at
    ///         temperature <c>T</c> is <c>L + (C_vap - C_liq) T</c>, where <c>C_vap</c> is the vapor's heat capacity per
    ///         unit. For water that is about 995 J/u at its boiling point, not 540.</para>
    ///
    ///     <para>Left so on purpose: firefighting was tuned against it, and pipes and puddles agree with each other.</para>
    /// </remarks>
    [DataField]
    public float? LatentHeat;

    /// <summary>
    ///     Heat of fusion, in joules per unit. Defaults to <see cref="KsPhaseMath.DefaultFusionHeat"/>.
    /// </summary>
    [DataField]
    public float? FusionHeat;

    /// <summary>
    ///     <c>k_fus = ΔS_fus / R</c> (dimensionless, real and per mole), which sets how far what is dissolved in it lowers
    ///         its freezing point. Defaults to water's, <see cref="KsFluidmos.DefaultFusionEntropy"/>. Never derived from
    ///         <see cref="FusionHeat"/>.
    /// </summary>
    [DataField]
    public float? FusionEntropy;

    /// <summary>
    ///     Moles of vapor a unit becomes. Defaults to one gram per unit over the molar mass.
    /// </summary>
    [DataField]
    public float? MolesPerUnit;

    /// <summary>
    ///     The vapor-pressure curve's steepness, <c>k = ΔS_vap / R</c> (dimensionless, real and per mole). Defaults to
    ///         Trouton's rule, <see cref="KsFluidmos.DefaultVaporizationEntropy"/>; set it from the real heat of
    ///         vaporization, <c>ΔH_vap / (R Tb)</c>, for reagents that break the rule. Never derived from
    ///         <see cref="LatentHeat"/>.
    /// </summary>
    [DataField]
    public float? VaporizationEntropy;

    /// <summary>
    ///     The atmos gas this reagent's vapor is. Its vapor then lives in the mixture's gas moles, spreads across tiles as
    ///         gas, and condenses back into this reagent. Opt-in, and each gas may be linked from one reagent only.
    /// </summary>
    [DataField]
    public Gas? Gas;

    /// <summary>
    ///     The family it mixes as, for non-ideal mixing and immiscibility. None mixes ideally with everything.
    /// </summary>
    [DataField]
    public ProtoId<KsFluidMixingFamilyPrototype>? MixingFamily;

    /// <summary>
    ///     How readily it dissolves in a supercritical gas, scaling how far that raises its vapor pressure. 1 by default;
    ///         lower for a polar reagent, such as water, that a nonpolar solvent like carbon dioxide barely takes up.
    /// </summary>
    [DataField]
    public float? SupercriticalAffinity;

    /// <summary>
    ///     Share of the vapor around someone that reacts with their skin every second, as touching the reagent does, and is
    ///         used up by it. 0 by default: fumes work only on those who breathe them.
    /// </summary>
    [DataField]
    public float VaporTouchRate;
}
