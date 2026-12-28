using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._KS14.KsPopup;
using Content.Shared.Administration.Logs;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     What someone sent flying can be sent into, a <see cref="KsShoveObstacleComponent"/> or a wall: finds it behind them,
///         and knocks them over against it. Used by shoves (<see cref="ComplexShoveSystem"/>) and by thrown people.
/// </summary>
public sealed partial class KsShoveObstacleSystem : EntitySystem
{
    [Dependency] private ClimbSystem _climbSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private KsPopupSystem _ksPopupSystem = default!;
    [Dependency] private KsShoveParalyzedSystem _shoveParalyzedSystem = default!;
    [Dependency] private RayCastSystem _rayCastSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedStunSystem _stunSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    /// <summary>
    ///     Scratch set for <see cref="TryGetObstacle"/>.
    /// </summary>
    private readonly HashSet<Entity<KsShoveObstacleComponent>> _obstacles = new();

    /// <summary>
    ///     Offers the shove to each <see cref="KsShoveObstacleComponent.TakesWhoStandsInIt"/> obstacle the target stands
    ///         in, highest priority first, until one handles its <see cref="KsShoveCollideEvent"/>.
    /// </summary>
    public bool TryShoveIntoStoodIn(Entity<ComplexShoveComponent> shover, EntityUid target, MapCoordinates targetPosition,
        out EntityUid? obstacle)
    {
        obstacle = null;
        _obstacles.Clear();
        _entityLookupSystem.GetEntitiesInRange(targetPosition, shover.Comp.ProbeRadius, _obstacles);

        // Copied out: a handler may shove something on, which looks obstacles up again.
        var stoodIn = new ValueList<Entity<KsShoveObstacleComponent>>();
        foreach (var candidate in _obstacles)
        {
            if (candidate.Comp.TakesWhoStandsInIt && candidate.Owner != shover.Owner && candidate.Owner != target)
                stoodIn.Add(candidate);
        }

        stoodIn.Sort(static (a, b) => b.Comp.Priority.CompareTo(a.Comp.Priority));
        foreach (var candidate in stoodIn)
        {
            if (!RaiseCollide(shover, target, candidate))
                continue;

            obstacle = candidate.Owner;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Lets the obstacle replace what being sent into it does.
    /// </summary>
    /// <returns>Whether it did.</returns>
    private bool RaiseCollide(EntityUid source, EntityUid target, EntityUid obstacle)
    {
        var collide = new KsShoveCollideEvent(source, target, obstacle);
        RaiseLocalEvent(obstacle, ref collide);
        return collide.Handled;
    }

    /// <summary>
    ///     The <see cref="KsShoveObstacleComponent"/> behind <paramref name="target"/>, at the end of the shover's probe.
    /// </summary>
    /// <param name="ignoreUnderTarget">Skip an obstacle the target is lying on (within <see cref="ComplexShoveComponent.OnObstacleDistance"/>).</param>
    public bool TryGetObstacle(Entity<ComplexShoveComponent> shover, EntityUid target, MapCoordinates targetPosition,
        Vector2 direction, [NotNullWhen(true)] out Entity<KsShoveObstacleComponent>? obstacle, bool ignoreUnderTarget = false)
    {
        obstacle = null;
        _obstacles.Clear();
        var probe = targetPosition.Offset(direction * shover.Comp.ObstacleProbeDistance);
        _entityLookupSystem.GetEntitiesInRange(probe, shover.Comp.ProbeRadius, _obstacles);

        foreach (var candidate in _obstacles)
        {
            if (candidate.Owner == shover.Owner || candidate.Owner == target)
                continue;

            if (candidate.Comp.IgnoredWhileDown && _standingStateSystem.IsDown(candidate.Owner))
                continue;

            // Someone lying on a table is not behind it: joined tables reach under the probe, and the next one is the obstacle.
            if (ignoreUnderTarget &&
                (_transformSystem.GetMapCoordinates(candidate).Position - targetPosition.Position).Length() < shover.Comp.OnObstacleDistance)
            {
                continue;
            }

            if (obstacle == null || candidate.Comp.Priority > obstacle.Value.Comp.Priority)
                obstacle = candidate;
        }

        return obstacle != null;
    }

    /// <summary>
    ///     Knocks <paramref name="target"/> over against <paramref name="obstacle"/>, as a shove into it does, and
    ///         whoever the obstacle is with it. Also used for a grabbed person thrown into one.
    /// </summary>
    /// <param name="source">Who sent them flying, for the popups, sounds and logs.</param>
    /// <param name="popups">Shown instead of the obstacle's own <see cref="KsShoveObstacleComponent.Popups"/>.</param>
    /// <param name="announce">False to do it without popups or sound, for a caller that has announced this already.</param>
    public void KnockIntoObstacle(EntityUid source, EntityUid target, Entity<KsShoveObstacleComponent> obstacle,
        KsAudiencePopups? popups = null, bool announce = true)
    {
        if (RaiseCollide(source, target, obstacle))
            return;

        if (CanPlaceOnto(obstacle))
            _climbSystem.Climb(target, source, obstacle, silent: true);

        if (_stunSystem.TryKnockdown(target, obstacle.Comp.KnockdownTime, drop: false) &&
            obstacle.Comp.ParalyzeTime is { } paralyzeTime)
        {
            _shoveParalyzedSystem.ParalyzeBriefly(target, paralyzeTime, drop: false);
        }

        if (obstacle.Comp.CollateralKnockdownTime is { } collateralTime)
            _stunSystem.TryKnockdown(obstacle.Owner, collateralTime, drop: false);

        AnnounceObstacle(source, target, obstacle, popups ?? obstacle.Comp.Popups, announce);
    }

    /// <summary>
    ///     A shove on someone lying down, with an obstacle behind them. They aren't knocked down again, so only an
    ///         obstacle that takes them does anything: one they are put onto, as a table, or one whose
    ///         <see cref="KsShoveCollideEvent"/> handler takes the shove, as an open closet.
    /// </summary>
    public bool TrySendDownedInto(Entity<ComplexShoveComponent> shover, EntityUid target, MapCoordinates targetPosition,
        Entity<KsShoveObstacleComponent> obstacle)
    {
        // Lying on it already: this is a shove along it, not onto it.
        var obstaclePosition = _transformSystem.GetMapCoordinates(obstacle);
        if ((obstaclePosition.Position - targetPosition.Position).Length() < shover.Comp.OnObstacleDistance)
            return false;

        if (RaiseCollide(shover, target, obstacle))
            return true;

        if (!CanPlaceOnto(obstacle))
            return false;

        _climbSystem.Climb(target, shover, obstacle, silent: true);
        AnnounceObstacle(shover, target, obstacle, obstacle.Comp.Popups);
        return true;
    }

    private bool CanPlaceOnto(Entity<KsShoveObstacleComponent> obstacle)
    {
        return obstacle.Comp.PlaceOnto && HasComp<ClimbableComponent>(obstacle);
    }

    /// <summary>
    ///     The sound, popups and log of someone being sent into an obstacle.
    /// </summary>
    private void AnnounceObstacle(EntityUid source, EntityUid target, Entity<KsShoveObstacleComponent> obstacle,
        KsAudiencePopups popups, bool announce = true)
    {
        if (announce)
        {
            _audioSystem.PlayPredicted(obstacle.Comp.Sound, obstacle, source, AudioParams.Default.WithVariation(0.05f));

            _ksPopupSystem.PopupUserTargetOthers(target, source, target, popups, PopupType.MediumCaution,
                ("shover", Identity.Entity(source, EntityManager)),
                ("target", Identity.Entity(target, EntityManager)),
                ("obstacle", Identity.Entity(obstacle, EntityManager)));
        }

        // Nobody sent them, as with someone thrown by a blast, when they stand in as their own source.
        if (source == target)
        {
            _adminLogger.Add(LogType.DisarmedKnockdown, LogImpact.Medium,
                $"{ToPrettyString(target):target} was sent into {ToPrettyString(obstacle):obstacle} by nobody");
        }
        else
        {
            _adminLogger.Add(LogType.DisarmedKnockdown, LogImpact.Medium,
                $"{ToPrettyString(source):user} sent {ToPrettyString(target):target} into {ToPrettyString(obstacle):obstacle}");
        }
    }

    /// <summary>
    ///     Knocks <paramref name="target"/> down against a wall, or anything solid with no obstacle component.
    /// </summary>
    /// <param name="resistedPopups">Shown instead of <paramref name="popups"/> when the knockdown didn't take, such as
    ///     while weightless.</param>
    /// <param name="downedPopups">Shown instead of <paramref name="popups"/> when they were lying down already, as
    ///     someone thrown may be: they can't be said to go down. Without it, <paramref name="popups"/> is shown.</param>
    /// <param name="announce">As for <see cref="KnockIntoObstacle"/>.</param>
    /// <param name="paralyzeTime">How long the knockdown also paralyzes them for, as <see cref="KsShoveParalyzedSystem.ParalyzeBriefly"/>.</param>
    public void KnockIntoWall(EntityUid source, EntityUid target, TimeSpan knockdownTime, SoundSpecifier? sound,
        KsAudiencePopups popups, KsAudiencePopups resistedPopups, KsAudiencePopups? downedPopups = null,
        bool announce = true, TimeSpan? paralyzeTime = null)
    {
        var wasDown = _standingStateSystem.IsDown(target);
        var knockedDown = _stunSystem.TryKnockdown(target, knockdownTime, drop: false);
        if (knockedDown && paralyzeTime is { } time)
            _shoveParalyzedSystem.ParalyzeBriefly(target, time, drop: false);

        if (announce)
        {
            _audioSystem.PlayPredicted(sound, target, source, AudioParams.Default.WithVariation(0.05f));

            var shownPopups = !knockedDown ? resistedPopups
                : wasDown && downedPopups != null ? downedPopups.Value
                : popups;
            _ksPopupSystem.PopupUserTargetOthers(target, source, target, shownPopups, PopupType.MediumCaution,
                ("shover", Identity.Entity(source, EntityManager)),
                ("target", Identity.Entity(target, EntityManager)));
        }

        if (!knockedDown)
            return;

        if (source == target)
        {
            _adminLogger.Add(LogType.DisarmedKnockdown, LogImpact.Medium,
                $"{ToPrettyString(target):target} was sent into a wall by nobody");
        }
        else
        {
            _adminLogger.Add(LogType.DisarmedKnockdown, LogImpact.Medium,
                $"{ToPrettyString(source):user} sent {ToPrettyString(target):target} into a wall");
        }
    }

    /// <summary>
    ///     Whether there is a wall, or anything else solid and still, behind <paramref name="targetPosition"/>.
    /// </summary>
    public bool IsBlocked(Entity<ComplexShoveComponent> shover, MapCoordinates targetPosition, Vector2 direction)
    {
        var result = _rayCastSystem.CastRayClosest(
            targetPosition.MapId,
            targetPosition.Position,
            direction * shover.Comp.ProbeDistance,
            new QueryFilter { LayerBits = 0L, Flags = QueryFlags.Static, MaskBits = shover.Comp.CollisionMask });

        return result.Hit;
    }
}
