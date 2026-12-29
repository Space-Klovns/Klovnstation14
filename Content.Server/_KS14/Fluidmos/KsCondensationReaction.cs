using Content.Server.Atmos;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Reactions;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using JetBrains.Annotations;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     Condenses a linked gas out of a tile's air into a puddle of its reagent, once its partial pressure passes
///         saturation by <see cref="KsFluidmos.SupersaturationMargin"/>: steam vented into a cold room fogs and leaves
///         water on the floor, and cryo leaks pool as liquid oxygen and nitrogen.
/// </summary>
/// <remarks>
///     <para>
///         How much is <see cref="KsTileCondensation"/>'s, shared with vapor that has no gas.
///     </para>
///     <para>
///         The energy is <c>BoilTileEffect</c>'s accounting in reverse: the condensed units take their sensible heat
///             into the puddle and release their latent heat into the air, which warms. The puddle is spilled on the
///             next update, outside atmos processing. Only tiles: pipes condense through the phase step.
///     </para>
///     <para>
///         Each prototype's maximum temperature is its gas's critical temperature, so nothing condenses above it.
///     </para>
/// </remarks>
[UsedImplicitly]
[DataDefinition]
public sealed partial class KsCondensationReaction : IGasReactionEffect
{
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsFluidmosTileSystem _tileSystem = default!;

    /// <summary>
    ///     The linked gas that condenses.
    /// </summary>
    [DataField(required: true)]
    public Gas Gas;

    public ReactionResult React(GasMixture mixture, IGasMixtureHolder? holder, AtmosphereSystem atmosphereSystem, float heatScale)
    {
        if (holder is not TileAtmosphere tileAtmosphere ||
            mixture.Immutable ||
            mixture.Volume <= 0f ||
            _propertiesSystem.ByGas[(int)Gas] is not { Volatile: true } properties)
            return ReactionResult.NoReaction;

        // Nearly every humid tile stops here.
        var moles = mixture.GetMoles(Gas);
        if (KsTileCondensation.GetExcessMoles(properties, mixture, moles) <= 0f)
            return ReactionResult.NoReaction;

        var temperature = mixture.Temperature;
        var heatCapacity = atmosphereSystem.GetHeatCapacity(mixture, applyScaling: true);
        // Tile air reacts once per atmos cycle, not once per atmos tick (a fire makes it react more often).
        var units = KsTileCondensation.GetCondensingUnits(properties, mixture, moles, heatCapacity, atmosphereSystem.RealAtmosTime());
        if (units <= 0f || !_tileSystem.CanHoldPuddle(tileAtmosphere.GridIndex, tileAtmosphere.GridIndices))
            return ReactionResult.NoReaction;

        // The reverse of boiling: the liquid leaves with its sensible heat, and its latent heat stays in the air.
        var energy = heatCapacity * temperature - units * properties.SpecificHeat * temperature + units * properties.LatentHeat;

        mixture.AdjustMoles(Gas, -units * properties.MolesPerUnit);

        var heatCapacityAfter = atmosphereSystem.GetHeatCapacity(mixture, applyScaling: true);
        if (heatCapacityAfter > Atmospherics.MinimumHeatCapacity)
            mixture.Temperature = MathF.Max(energy / heatCapacityAfter, Atmospherics.TCMB);

        _tileSystem.QueueCondensate(tileAtmosphere.GridIndex, tileAtmosphere.GridIndices,
            new Solution(properties.Id, FixedPoint2.New(units)) { Temperature = temperature });
        return ReactionResult.Reacting;
    }
}
