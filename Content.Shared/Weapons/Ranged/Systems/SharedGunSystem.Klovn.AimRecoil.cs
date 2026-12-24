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
    ///     The spread <paramref name="gunComponent"/> would fire its next round with, now or as soon as it can: what
    ///         <see cref="GetRecoilAngle"/> makes of it, without its side effects. A round lands within half of it either way.
    /// </summary>
    /// <param name="shooterUid">Who would fire it: a player, whose movement widens it.</param>
    /// <param name="aim">Which way it is aimed, on the map.</param>
    public Angle KsGetNextSpread(Entity<GunComponent> gun, EntityUid shooterUid, Vector2 aim)
    {
        var gunComponent = gun.Comp;
        var firesAt = gunComponent.NextFire > Timing.CurTime ? gunComponent.NextFire : Timing.CurTime;
        var settled = (firesAt - gunComponent.LastFire).TotalSeconds;
        var settledSpread = Math.Clamp(
            gunComponent.CurrentAngle.Theta + gunComponent.AngleIncreaseModified.Theta - gunComponent.AngleDecayModified.Theta * settled,
            gunComponent.MinAngleModified.Theta,
            Math.Max(gunComponent.MinAngleModified.Theta, gunComponent.MaxAngleModified.Theta));
        return new Angle(settledSpread + _ksMovementSpreadSystem.GetSpread(gun.Owner, shooterUid, aim).Theta);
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
