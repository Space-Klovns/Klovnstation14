using Content.Server.Atmos;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Reactions;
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
///         This only queues the tile, while it has steam to spare: <see cref="KsTileCondensationSystem"/> condenses it on one
///             of the next ticks, outside atmos processing. Only tiles: pipes condense through the phase step.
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
    [Dependency] private KsTileCondensationSystem _condensationSystem = default!;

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

        // Tile air reacts once per atmos cycle, not once per atmos tick (a fire makes it react more often).
        var seconds = atmosphereSystem.RealAtmosTime();
        var turn = new KsTileCondensation.Turn(mixture, atmosphereSystem.GetHeatCapacity(mixture, applyScaling: true), seconds, KsTileCondensationSystem.MinimumGasUnitsPerCycle / seconds);
        // Too little past saturation, or no room for its heat, and it would keep the tile awake for nothing.
        if (turn.GetUnits(properties, moles).MaximumUnits < (float)FixedPoint2.Epsilon ||
            !_tileSystem.CanHoldPuddle(tileAtmosphere.GridIndex, tileAtmosphere.GridIndices))
            return ReactionResult.NoReaction;

        _condensationSystem.Queue(tileAtmosphere.GridIndex, tileAtmosphere.GridIndices, Gas, seconds);
        return ReactionResult.Reacting;
    }
}
