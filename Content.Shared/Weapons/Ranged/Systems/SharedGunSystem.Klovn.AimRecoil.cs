using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Shared.Weapons.Ranged.Systems;

// Partial: recoil that pushes a player's aim (KsAimRecoilComponent), kept apart from the upstream shooting code.
public abstract partial class SharedGunSystem
{
    [Dependency] private KsAimRecoilSystem _ksAimRecoilSystem = default!;

    /// <summary>
    ///     The spread <paramref name="gunComponent"/> would fire its next round with, now or as soon as it can: what
    ///         <see cref="GetRecoilAngle"/> makes of it, without its side effects. A round lands within half of it either way.
    /// </summary>
    public Angle KsGetNextSpread(GunComponent gunComponent)
    {
        var firesAt = gunComponent.NextFire > Timing.CurTime ? gunComponent.NextFire : Timing.CurTime;
        var settled = (firesAt - gunComponent.LastFire).TotalSeconds;
        return new Angle(Math.Clamp(
            gunComponent.CurrentAngle.Theta + gunComponent.AngleIncreaseModified.Theta - gunComponent.AngleDecayModified.Theta * settled,
            gunComponent.MinAngleModified.Theta,
            Math.Max(gunComponent.MinAngleModified.Theta, gunComponent.MaxAngleModified.Theta)));
    }

    /// <summary>
    ///     Where a shot goes, given where it was aimed. The gun keeps the aim as it was given
    ///         (<see cref="GunComponent.ShootCoordinates"/>): the server goes on with a late burst from that, and would push
    ///         it twice otherwise.
    /// </summary>
    private EntityCoordinates KsPushAim(EntityUid gunUid, EntityCoordinates from, EntityCoordinates aim)
    {
        if (!_ksPredictedSpawnSystem.InUserPrediction || _ksAimRecoilSystem.GetOffset(gunUid) == Angle.Zero)
            return aim;

        var pushed = _ksAimRecoilSystem.GetPushedAim(gunUid, TransformSystem.ToMapCoordinates(from), TransformSystem.ToMapCoordinates(aim));
        return TransformSystem.ToCoordinates(aim.EntityId, pushed);
    }

    /// <summary>
    ///     Pushes the player's aim for the shot they just fired. Nothing for a shot that is not a player's own.
    /// </summary>
    private void KsKickAim(EntityUid gunUid, TimeSpan readyAt)
    {
        if (_ksPredictedSpawnSystem.InUserPrediction)
            _ksAimRecoilSystem.Kick(gunUid, readyAt);
    }
}
