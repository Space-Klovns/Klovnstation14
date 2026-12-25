using System.Numerics;
using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Content.Shared._KS14.Weapons.Ranged.MovementSpread;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Shared.Weapons.Ranged.Systems;

// Partial: what recoil (KsAimRecoilComponent) and moving (KsMovementSpreadComponent) do to a player's aim, kept apart from the upstream shooting code.
public abstract partial class SharedGunSystem
{
    [Dependency] private KsAimRecoilSystem _ksAimRecoilSystem = default!;
    [Dependency] private KsMovementSpreadSystem _ksMovementSpreadSystem = default!;

    /// <summary>
    ///     How much wider than at rest firing has made <paramref name="gunComponent"/>'s spread, for the round it fires now or
    ///         as soon as it can: what <see cref="GetRecoilAngle"/> makes of it, without its side effects. What widens the
    ///         spread otherwise (holding the gun in one hand, moving) is not in it.
    /// </summary>
    public Angle KsGetBuiltUpSpread(GunComponent gunComponent)
    {
        var firesAt = gunComponent.NextFire > Timing.CurTime ? gunComponent.NextFire : Timing.CurTime;
        var settled = (firesAt - gunComponent.LastFire).TotalSeconds;
        var spread = gunComponent.CurrentAngle.Theta + gunComponent.AngleIncreaseModified.Theta - gunComponent.AngleDecayModified.Theta * settled;
        var most = Math.Max(gunComponent.MaxAngleModified.Theta - gunComponent.MinAngleModified.Theta, 0.0);
        return new Angle(Math.Clamp(spread - gunComponent.MinAngleModified.Theta, 0.0, most));
    }

    /// <summary>
    ///     What the shooter's movement adds to the spread of the shot being fired. Nothing for a shot that is not a player's
    ///         own: an NPC keeps its rounds off its friends by the gun's own spread.
    /// </summary>
    private Angle KsGetMovementSpread(EntityUid gunUid, EntityUid? shooterUid, Angle direction)
    {
        return shooterUid != null && _ksPredictedSpawnSystem.InUserPrediction
            ? _ksMovementSpreadSystem.GetSpread(gunUid, shooterUid.Value, direction.ToVec())
            : Angle.Zero;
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
