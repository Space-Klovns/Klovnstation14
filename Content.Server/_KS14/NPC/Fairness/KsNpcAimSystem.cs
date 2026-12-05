using System.Numerics;
using Content.Server._KS14.NPC.Meters;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Pinning;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     The error model for an NPC's aim (<see cref="KsNpcAimSettings"/>), for one with <see cref="KsNpcFairnessComponent.Aim"/>.
///         Three parts, which ranged NPC combat applies to the aim point just before the fire lane check, so that check sees
///         the shot as it will go:
///     <list type="bullet">
///         <item>the spread: widest on the first shot of a burst, tightening evenly to nothing as it keeps firing, and wider
///             while under fire (<see cref="GetSpread"/>), rolled once a shot as a share of it;</item>
///         <item>a late picture of how fast the target moves, which moves the lead it takes;</item>
///         <item>nothing at all at point blank.</item>
///     </list>
///     Does nothing, and rolls nothing, for an NPC without settings, so every other NPC's rolls are as they were.
/// </summary>
public sealed partial class KsNpcAimSystem : EntitySystem
{
    /// <summary>
    ///     How fast a round travels, which turns a distance into the time the target has to move on in
    ///         (<c>NPCCombatSystem.ShootSpeed</c>, the speed it leads by).
    /// </summary>
    private const float ProjectileSpeed = 20f;

    /// <summary>
    ///     The range inside which an NPC never misses, as a share of its perception's <c>ProximityRange</c>.
    /// </summary>
    private const float PointBlankShare = 0.5f;

    /// <summary>
    ///     The range inside which it never misses, for an NPC without perception, in tiles.
    /// </summary>
    private const float DefaultPointBlankRange = 1.25f;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private NpcMeterSystem _npcMeterSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;
    [Dependency] private EntityQuery<NpcPerceptionComponent> _perceptionQuery = default!;
    [Dependency] private EntityQuery<NpcPinnableComponent> _pinnableQuery = default!;

    /// <summary>
    ///     Turns <paramref name="targetSpot"/> about <paramref name="worldPos"/> for however far off <paramref name="uid"/>'s
    ///         aim goes at <paramref name="targetUid"/> this shot, after moving it to where the target would be by the NPC's
    ///         own picture of how fast it moves. <paramref name="nextFire"/> is the gun's: it tells a new shot from a wait
    ///         for the same one. Called every tick it could shoot, which keeps the picture up to date.
    /// </summary>
    public void ApplyAim(
        EntityUid uid,
        EntityUid targetUid,
        Vector2 targetVelocity,
        float distance,
        Vector2 worldPos,
        TimeSpan nextFire,
        ref Vector2 targetSpot)
    {
        if (!_fairnessQuery.TryComp(uid, out var fairnessComponent) || fairnessComponent.Aim is not { } settings)
            return;

        var now = _gameTiming.CurTime;
        var entity = (uid, fairnessComponent);

        UpdateTracking(entity, settings, targetUid, targetVelocity, now);

        if (distance < GetPointBlankRange(uid))
            return;

        if (nextFire <= now)
            NoteShot(entity, settings, nextFire, now);

        targetSpot += (fairnessComponent.AimEstimatedVelocity - targetVelocity) * distance / ProjectileSpeed;

        var offset = new Angle(GetSpread(entity, now - fairnessComponent.BurstStartedAt).Theta * fairnessComponent.AimRoll);
        if (offset != Angle.Zero)
            targetSpot = worldPos + offset.RotateVec(targetSpot - worldPos);
    }

    /// <summary>
    ///     The most <paramref name="shooter"/> misses by now, either way, <paramref name="firingFor"/> into a burst: the first
    ///         shot spread, tightened evenly over the settle time, plus the suppression spread in proportion to its pinned
    ///         meter. Zero for one without settings.
    /// </summary>
    public Angle GetSpread(Entity<KsNpcFairnessComponent> shooter, TimeSpan firingFor)
    {
        if (shooter.Comp.Aim is not { } settings)
            return Angle.Zero;

        var settled = settings.SettleTime > TimeSpan.Zero
            ? Math.Clamp(firingFor / settings.SettleTime, 0d, 1d)
            : 1d;

        var spread = settings.FirstShotSpread.Theta * (1d - settled);

        if (settings.SuppressedSpread != Angle.Zero &&
            _pinnableQuery.TryComp(shooter.Owner, out var pinnableComponent))
        {
            spread += settings.SuppressedSpread.Theta * _npcMeterSystem.GetFraction(shooter.Owner, pinnableComponent.Meter);
        }

        return new Angle(spread);
    }

    /// <summary>
    ///     Brings the picture of the target's velocity up to date: the real one on a new target, or after a spell not
    ///         aiming, otherwise a step of the way to it.
    /// </summary>
    private static void UpdateTracking(
        Entity<KsNpcFairnessComponent> entity,
        KsNpcAimSettings settings,
        EntityUid targetUid,
        Vector2 targetVelocity,
        TimeSpan now)
    {
        var elapsed = now - entity.Comp.AimUpdatedAt;
        if (entity.Comp.AimTarget != targetUid || elapsed > settings.BurstGap)
        {
            entity.Comp.AimTarget = targetUid;
            entity.Comp.AimEstimatedVelocity = targetVelocity;
            entity.Comp.BurstStartedAt = now;
            entity.Comp.LastShotAt = now - settings.BurstGap - TimeSpan.FromTicks(1);
        }
        else if (settings.TrackLag > TimeSpan.Zero)
        {
            var step = (float) Math.Min(1d, elapsed / settings.TrackLag);
            entity.Comp.AimEstimatedVelocity += (targetVelocity - entity.Comp.AimEstimatedVelocity) * step;
        }
        else
        {
            entity.Comp.AimEstimatedVelocity = targetVelocity;
        }

        entity.Comp.AimUpdatedAt = now;
    }

    /// <summary>
    ///     A shot is due: a new one rolls its share of the spread, and starts a new burst when the last was long enough ago.
    /// </summary>
    private void NoteShot(Entity<KsNpcFairnessComponent> entity, KsNpcAimSettings settings, TimeSpan nextFire, TimeSpan now)
    {
        if (entity.Comp.RolledNextFire == nextFire)
            return;

        if (now - entity.Comp.LastShotAt > settings.BurstGap)
            entity.Comp.BurstStartedAt = now;

        entity.Comp.RolledNextFire = nextFire;
        entity.Comp.LastShotAt = now;
        entity.Comp.AimRoll = _random.NextFloat(-1f, 1f);
    }

    private float GetPointBlankRange(EntityUid uid)
    {
        return _perceptionQuery.TryComp(uid, out var perceptionComponent)
            ? perceptionComponent.ProximityRange * PointBlankShare
            : DefaultPointBlankRange;
    }
}
