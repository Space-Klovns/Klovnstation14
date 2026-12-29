using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared.Atmos;

namespace Content.Server._FarHorizons.Power.Generation.FissionGenerator;

public sealed partial class TurbineSystem
{
    /// <summary>
    ///     Takes <paramref name="volume"/> litres of the inlet, or as much of that as the liquid in it lets into the outlet.
    ///         Held back before the turbine rather than after it, so that it makes power only from what goes through.
    /// </summary>
    private GasMixture KsTakeInlet(Entity<TurbineComponent> entity, GasMixture inlet, GasMixture outlet, float volume)
    {
        // Ruined or too hot, it dumps what it takes onto its tile, which has room for anything.
        var dumps = (entity.Comp.Ruined || inlet.Temperature >= entity.Comp.MaxTemp) && _atmosphereSystem.GetTileMixture(entity.Owner) != null;
        if (!dumps)
            volume *= _atmosphereSystem.KsForcedShareThatFits(inlet, outlet, volume / inlet.Volume);

        return inlet.RemoveVolume(volume);
    }
}
