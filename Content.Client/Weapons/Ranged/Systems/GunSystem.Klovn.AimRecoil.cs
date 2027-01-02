using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Content.Shared.Mech.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Client.Weapons.Ranged.Systems;

// Partial: recoil that pushes the player's aim (KsAimRecoilComponent), kept apart from the upstream input code.
public sealed partial class GunSystem
{
    [Dependency] private KsAimRecoilSystem _ksAimRecoilSystem = default!;

    /// <summary>
    ///     The gun the local player's fire input fires, as <see cref="Update"/> finds it, and the entity it is aimed from.
    /// </summary>
    public bool KsTryGetLocalAimedGun(out Entity<GunComponent> gun, out EntityUid aimerUid)
    {
        gun = default;
        aimerUid = default;

        if (_player.LocalEntity is not { } playerUid)
            return false;

        aimerUid = playerUid;
        if (TryComp<VehicleOperatorComponent>(playerUid, out var vehicleOperatorComponent) &&
            vehicleOperatorComponent.Vehicle is { } mechUid && HasComp<MechComponent>(mechUid))
            aimerUid = mechUid;

        return KsTryGetAimedGun(playerUid, ref aimerUid, out gun);
    }

    /// <summary>
    ///     Where <paramref name="gun"/> would shoot with the mouse at <paramref name="mouse"/>.
    /// </summary>
    public MapCoordinates KsGetPushedAim(EntityUid gun, EntityUid aimerUid, MapCoordinates mouse)
    {
        return _ksAimRecoilSystem.GetPushedAim(gun, TransformSystem.GetMapCoordinates(aimerUid), mouse);
    }
}
