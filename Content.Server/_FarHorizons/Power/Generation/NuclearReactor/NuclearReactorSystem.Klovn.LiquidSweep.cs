using Content.Shared.Atmos;

namespace Content.Server._FarHorizons.Power.Generation.FissionGenerator;

public sealed partial class NuclearReactorSystem
{
    /// <summary>
    ///     Puts back into the inlet what the liquid in <paramref name="coolant"/> leaves no room for in the outlet. After it
    ///         went through the reactor, as some of it was still inside from earlier updates.
    /// </summary>
    private void KsReturnWhatDoesNotFit(GasMixture inlet, GasMixture outlet, GasMixture coolant)
    {
        var fits = _atmosphereSystem.KsForcedShareThatFits(coolant, outlet, share: 1f);
        if (fits < 1f)
            _atmosphereSystem.Merge(inlet, coolant.RemoveRatio(1f - fits));
    }
}
