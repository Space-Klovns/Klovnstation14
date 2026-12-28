using Content.Shared._KS14.CCVar;
using Content.Shared.Atmos;
using Robust.Shared.Configuration;

namespace Content.Server.Body.Systems;

public sealed partial class RespiratorSystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;

    /// <summary>
    ///     Adds vapor to a breath of the air around someone, as if it had been <see cref="KsCCVars.AtmosVaporBreathMultiplier"/>
    ///         times as large, since a breath is a tiny share of a tile. It comes out of that air.
    /// </summary>
    /// <remarks>
    ///     A breath from a tank stays as it is: only what somebody breathes from can hold liquid, and a room never does
    ///         (<see cref="GasMixture.FluidCapable"/>).
    /// </remarks>
    private void KsBreatheInVapor(GasMixture surroundings, GasMixture breath, float breathVolume)
    {
        if (surroundings is not { FluidCapable: false, Fluid: not null, Volume: > 0f })
            return;

        var drawn = MathF.Min(breathVolume / surroundings.Volume, 1f);
        var wanted = MathF.Min(drawn * _configurationManager.GetCVar(KsCCVars.AtmosVaporBreathMultiplier), 1f);
        // The breath has its plain share already.
        if (wanted > drawn)
            surroundings.KsMoveVaporTo(breath, (wanted - drawn) / (1f - drawn));
    }
}
