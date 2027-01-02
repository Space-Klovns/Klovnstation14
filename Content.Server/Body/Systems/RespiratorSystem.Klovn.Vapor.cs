using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Robust.Shared.Configuration;

namespace Content.Server.Body.Systems;

public sealed partial class RespiratorSystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private KsFluidmosPropertiesSystem _ksFluidmosPropertiesSystem = default!;

    /// <summary>
    ///     Makes the vapor in a breath of the air around someone as much as if it had been
    ///         <see cref="KsCCVars.AtmosVaporBreathMultiplier"/> times as large, since a breath is a tiny share of a tile. It
    ///         comes out of that air, and what their lungs have no room for stays there.
    /// </summary>
    /// <remarks>
    ///     A breath from a tank stays as it is: a tank hands over a packet of the breath's own size, all of which is the
    ///         breath already, and which is thrown away afterwards, so nothing may go back into it.
    /// </remarks>
    private void KsBreatheInVapor(EntityUid uid, GasMixture surroundings, GasMixture breath, float breathVolume)
    {
        // The plain share of thin vapor is too little to be moved, so the breath may have none yet.
        if (breath.Fluid == null && surroundings.Fluid == null || surroundings.Volume <= breathVolume)
            return;

        // The breath took its plain share, and that has to fit as well.
        breath.KsMoveVaporTo(surroundings);
        var units = surroundings.Fluid?.GetVaporUnits(_ksFluidmosPropertiesSystem) ?? 0f;
        if (units <= 0f)
            return;

        var plainShare = breathVolume / surroundings.Volume;
        var multiplier = KsCCVars.AtmosVaporBreathMultiplier.KsFiniteOrDefault(_configurationManager.GetCVar(KsCCVars.AtmosVaporBreathMultiplier));
        var share = Math.Clamp(plainShare * multiplier, plainShare, 1f);
        surroundings.KsMoveVaporTo(breath, MathF.Min(share, KsGetRoomForVapor(uid, breath) / units));
    }

    /// <summary>
    ///     How many units of vapor somebody's lungs can take along with the gas in <paramref name="breath"/>.
    /// </summary>
    private float KsGetRoomForVapor(EntityUid uid, GasMixture breath)
    {
        // Only the first of them handles a breath.
        return _body.TryGetOrgansWithComponent<LungComponent>(uid, out var lungs) ? _lungSystem.KsGetRoomForVapor(lungs[0], breath) : 0f;
    }
}
