using Content.Shared.Atmos;

namespace Content.Server.Atmos.Reactions;

public sealed partial class AmmoniaOxygenReaction
{
    /// <summary>
    ///     The mixture only burns at or above this pressure, in kPa. Zero burns at any pressure.
    /// </summary>
    [DataField]
    public float MinimumPressure;

    /// <summary>
    ///     Whether the air being reacted is at <see cref="MinimumPressure"/>. A hotspot reacts on a slice of its tile's
    ///         air that was heated to the flame, which reads as a different pressure from the tile's, so a tile's own
    ///         air is what counts: what is left of it, with the slice put back, at its temperature.
    /// </summary>
    public bool KsHasMinimumPressure(GasMixture mixture, IGasMixtureHolder? holder)
    {
        if (MinimumPressure <= 0f)
            return true;

        var pressure = mixture.Pressure;
        if (holder is TileAtmosphere { Air: { } tileAir } && tileAir != mixture && tileAir.TotalMoles > 0f)
        {
            // Goes through the tile's own pressure, so a liquid on the tile still takes up room.
            pressure = tileAir.Pressure * (tileAir.TotalMoles + mixture.TotalMoles) / tileAir.TotalMoles;
        }

        return pressure >= MinimumPressure;
    }
}
