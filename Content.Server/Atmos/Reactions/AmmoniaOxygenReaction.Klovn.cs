using Content.Shared.Atmos;

namespace Content.Server.Atmos.Reactions;

public sealed partial class AmmoniaOxygenReaction
{
    /// <summary>
    ///     The mixture only burns if it is at least this dense: the pressure it would have at
    ///         <see cref="Atmospherics.T20C"/>, in kPa. Zero burns at any density.
    /// </summary>
    [DataField]
    public float MinimumPressure;

    /// <summary>
    ///     Whether the air being reacted is dense enough to burn (<see cref="MinimumPressure"/>).
    /// </summary>
    /// <remarks>
    ///     Judged at a reference temperature, not the air's own: heat raises pressure without adding any gas, so on its
    ///         actual pressure a spark that heats a room's air would make that air dense enough to burn a cycle later.
    ///         A hotspot reacts on a slice of its tile's air with the tile's volume, so the slice counts together with
    ///         what is left of the tile's air.
    /// </remarks>
    public bool KsHasMinimumPressure(GasMixture mixture, IGasMixtureHolder? holder)
    {
        if (MinimumPressure <= 0f)
            return true;

        var moles = KsGasMoles(mixture);
        var freeVolume = mixture.FreeVolume;
        if (holder is TileAtmosphere { Air: { } tileAir } && tileAir != mixture)
        {
            moles += KsGasMoles(tileAir);
            freeVolume = tileAir.FreeVolume;
        }

        return freeVolume > 0f && moles * Atmospherics.R * Atmospherics.T20C / freeVolume >= MinimumPressure;
    }

    /// <summary>
    ///     Gas moles, unlinked vapor included.
    /// </summary>
    private static float KsGasMoles(GasMixture mixture)
    {
        return mixture.TotalMoles + (mixture.Fluid?.VaporMoles ?? 0f);
    }
}
