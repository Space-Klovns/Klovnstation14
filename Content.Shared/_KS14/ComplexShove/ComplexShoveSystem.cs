using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._KS14.KsPopup;
using Content.Shared.Administration.Logs;
using Content.Shared.Buckle;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     tgstation's shove. Resolved in this order:
///     <list type="number">
///         <item>Someone buckled to something is unaffected.</item>
///         <item>Someone standing in something that takes them, an open closet, goes into it.</item>
///         <item>Someone in crit or stamina crit is only pushed.</item>
///         <item><see cref="KsShoveAttemptEvent"/> lets something else take the shove, as a grab does to pin its victim.</item>
///         <item>Someone already down is kicked onto their side and paralyzed, once until they stand up.</item>
///         <item>Someone standing who wears or holds something shove immune (<see cref="KsShoveImmuneComponent"/>)
///             doesn't budge.</item>
///         <item>Someone shoved into a <see cref="KsShoveObstacleComponent"/> (a table, another person) is knocked over by it.</item>
///         <item>Someone shoved against a wall or anything else solid is knocked down, if an earlier shove staggered
///             them; if not, they are pushed and staggered.</item>
///         <item>Otherwise they are pushed away and staggered.</item>
///     </list>
///     Shoves do no stamina damage.
/// </summary>
public sealed partial class ComplexShoveSystem : EntitySystem
{
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private KsPopupSystem _ksPopupSystem = default!;
    [Dependency] private KsShoveImmuneSystem _shoveImmuneSystem = default!;
    [Dependency] private KsShoveObstacleSystem _shoveObstacleSystem = default!;
    [Dependency] private KsShoveParalyzedSystem _shoveParalyzedSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private MovementModStatusSystem _movementModStatusSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;

    /// <summary>
    ///     The stock disarm's popups (<c>prefix + popup-message-...</c>), kept for a shove that only pushes.
    /// </summary>
    private const string PushPopupPrefix = "disarm-action-shove-";

    [SubscribeLocalEvent]
    private void OnDisarmed(Entity<StandingStateComponent> target, ref DisarmedEvent args)
    {
        if (args.Handled || !TryComp<ComplexShoveComponent>(args.Source, out var shoveComponent) ||
            !TryGetShoveDirection(args.Source, target, out var direction, out var targetPosition))
        {
            return;
        }

        args.Handled = true;
        Entity<ComplexShoveComponent> shover = (args.Source, shoveComponent);
        var outcome = ResolveShove(shover, target, direction.Value, targetPosition.Value, out var obstacle);

        // A plain push, or a shove that came to nothing, keeps the stock popups. Every other outcome has already told
        // everyone what happened.
        if (outcome is KsShoveOutcome.Pushed or KsShoveOutcome.Unmoved)
            args.PopupPrefix = PushPopupPrefix;
        else
            args.KsPopupHandled = true;

        var shovedEvent = new KsShovedEvent(args.Source, target, outcome, obstacle);
        RaiseLocalEvent(target, ref shovedEvent);
    }

    private KsShoveOutcome ResolveShove(Entity<ComplexShoveComponent> shover, Entity<StandingStateComponent> target,
        Vector2 direction, MapCoordinates targetPosition, out EntityUid? obstacle)
    {
        obstacle = null;

        // Someone strapped in stays put: a seat, a bed or a rollerbed holds them against any shove.
        if (_buckleSystem.IsBuckled(target))
            return KsShoveOutcome.Unmoved;

        // Someone standing in something that takes them, an open closet, goes into it whatever else is true of them.
        if (_shoveObstacleSystem.TryShoveIntoStoodIn(shover, target, targetPosition, out obstacle))
            return KsShoveOutcome.Obstacle;

        // Someone already out of the fight, in crit or stamina crit, is only pushed: nothing to knock down, kick or pin.
        if (_mobStateSystem.IsIncapacitated(target) || CompOrNull<StaminaComponent>(target)?.Critical == true)
        {
            Push(shover, target, direction, targetDown: true);
            return KsShoveOutcome.Pushed;
        }

        var attempt = new KsShoveAttemptEvent(shover, target);
        RaiseLocalEvent(target, ref attempt);
        if (attempt.Handled)
            return KsShoveOutcome.Handled;

        return _standingStateSystem.IsDown(target.AsNullable())
            ? ResolveDownedShove(shover, target, direction, targetPosition, out obstacle)
            : ResolveStandingShove(shover, target, direction, targetPosition, out obstacle);
    }

    /// <summary>
    ///     Someone already down can't be knocked down again: they're kicked over, then disarmed against a wall, then only
    ///         pushed, with no stagger either: that waits until they've stood up.
    /// </summary>
    private KsShoveOutcome ResolveDownedShove(Entity<ComplexShoveComponent> shover, EntityUid target, Vector2 direction,
        MapCoordinates targetPosition, out EntityUid? obstacle)
    {
        obstacle = null;

        // Knocked down again they can't be, but they can still be sent onto a table, or into a closet, behind them.
        if (_shoveObstacleSystem.TryGetObstacle(shover, target, targetPosition, direction, out var behind, ignoreUnderTarget: true) &&
            _shoveObstacleSystem.TrySendDownedInto(shover, target, targetPosition, behind.Value))
        {
            obstacle = behind.Value.Owner;
            return KsShoveOutcome.Obstacle;
        }

        var outcome = KickWhileDown(shover, target, targetPosition, direction);
        if (outcome == KsShoveOutcome.Pushed)
            Push(shover, target, direction, targetDown: true);

        return outcome;
    }

    private KsShoveOutcome ResolveStandingShove(Entity<ComplexShoveComponent> shover, EntityUid target, Vector2 direction,
        MapCoordinates targetPosition, out EntityUid? obstacle)
    {
        obstacle = null;

        // Armour or a shield keeps someone on their feet. It doesn't help once they're down, which is handled before.
        if (_shoveImmuneSystem.IsShoveImmune(target))
        {
            PopupShove(shover, target, shover.Comp.ImmunePopups, PopupType.Small);
            return KsShoveOutcome.Resisted;
        }

        if (_shoveObstacleSystem.TryGetObstacle(shover, target, targetPosition, direction, out var found))
        {
            obstacle = found.Value.Owner;
            _shoveObstacleSystem.KnockIntoObstacle(shover, target, found.Value);
            return KsShoveOutcome.Obstacle;
        }

        // Every shove pushes, wall or no wall.
        Push(shover, target, direction, targetDown: false);

        // A wall puts down someone already staggered by a shove. The first shove against one only staggers them.
        if (_shoveObstacleSystem.IsBlocked(shover, targetPosition, direction) &&
            (!shover.Comp.BlockedKnockdownNeedsStagger ||
             _statusEffectsSystem.HasStatusEffect(target, shover.Comp.StaggerEffect)))
        {
            _shoveObstacleSystem.KnockIntoWall(shover, target, shover.Comp.BlockedKnockdownTime, shover.Comp.BlockedSound,
                shover.Comp.BlockedPopups, shover.Comp.BlockedResistedPopups,
                paralyzeTime: shover.Comp.BlockedParalyzeTime);
            return KsShoveOutcome.Blocked;
        }

        Stagger(shover, target);
        return KsShoveOutcome.Pushed;
    }

    private void Stagger(Entity<ComplexShoveComponent> shover, EntityUid target)
    {
        _movementModStatusSystem.TryUpdateMovementSpeedModDuration(target,
            shover.Comp.StaggerEffect,
            shover.Comp.StaggerTime,
            shover.Comp.StaggerSpeedModifier);

        if (shover.Comp.StaggerJitterAmplitude > 0f)
        {
            _jitteringSystem.DoJitter(target, shover.Comp.StaggerTime, refresh: true,
                amplitude: shover.Comp.StaggerJitterAmplitude, frequency: shover.Comp.StaggerJitterFrequency);
        }
    }

    /// <summary>
    ///     Whether what is behind <paramref name="target"/> lets a shove knock things out of their hands: a wall, by
    ///         <see cref="ComplexShoveComponent.DisarmAgainstWalls"/>, or an obstacle with
    ///         <see cref="KsShoveObstacleComponent.DisarmsAgainst"/>. <see cref="KsCanShoveDisarmEvent"/> has the last word.
    /// </summary>
    public bool CanDisarmAgainst(Entity<ComplexShoveComponent> shover, EntityUid target, MapCoordinates targetPosition,
        Vector2 direction)
    {
        EntityUid? surface = null;
        var allowed = false;

        if (_shoveObstacleSystem.TryGetObstacle(shover, target, targetPosition, direction, out var obstacle))
        {
            surface = obstacle.Value.Owner;
            allowed = obstacle.Value.Comp.DisarmsAgainst;
        }
        else if (_shoveObstacleSystem.IsBlocked(shover, targetPosition, direction))
        {
            allowed = shover.Comp.DisarmAgainstWalls;
        }

        var check = new KsCanShoveDisarmEvent(shover, target, surface, allowed);
        RaiseLocalEvent(target, ref check);
        return check.Allowed;
    }

    /// <summary>
    ///     A shove on someone lying down: the first kicks them onto their side and paralyzes them, the next, against a
    ///         wall, makes them drop everything they hold. Neither repeats until they have stood up again.
    /// </summary>
    /// <returns><see cref="KsShoveOutcome.Pushed"/> when there is nothing left to do but push them.</returns>
    private KsShoveOutcome KickWhileDown(Entity<ComplexShoveComponent> shover, EntityUid target,
        MapCoordinates targetPosition, Vector2 direction)
    {
        if (!_shoveParalyzedSystem.IsParalyzed(target))
        {
            if (!_shoveParalyzedSystem.TryKickOver(target, shover.Comp.ChainParalyzeTime))
                return KsShoveOutcome.Pushed;

            PopupShove(shover, target, shover.Comp.ParalyzePopups, PopupType.MediumCaution);
            _adminLogger.Add(LogType.DisarmedKnockdown, LogImpact.Medium,
                $"{ToPrettyString(shover):user} kicked {ToPrettyString(target):target} onto their side");
            return KsShoveOutcome.Paralyzed;
        }

        // The probe only while a disarm is still possible.
        if (_shoveParalyzedSystem.IsDisarmed(target) || !CanDisarmAgainst(shover, target, targetPosition, direction))
            return KsShoveOutcome.Pushed;

        _shoveParalyzedSystem.Disarm(target);
        PopupShove(shover, target, shover.Comp.DisarmPopups, PopupType.MediumCaution);
        _adminLogger.Add(LogType.DisarmedAction, LogImpact.Medium,
            $"{ToPrettyString(shover):user} kicked everything out of {ToPrettyString(target):target}'s hands");
        return KsShoveOutcome.Disarmed;
    }

    private void PopupShove(EntityUid shover, EntityUid target, KsAudiencePopups popups, PopupType type)
    {
        _ksPopupSystem.PopupUserTargetOthers(target, shover, target, popups, type,
            ("shover", Identity.Entity(shover, EntityManager)),
            ("target", Identity.Entity(target, EntityManager)));
    }

    private void Push(Entity<ComplexShoveComponent> shover, EntityUid target, Vector2 direction, bool targetDown)
    {
        var pushPower = targetDown ? shover.Comp.DownedPushPower : shover.Comp.StandingPushPower;
        _physicsSystem.ApplyLinearImpulse(target, direction * pushPower);
    }

    private bool TryGetShoveDirection(EntityUid shover, EntityUid target, [NotNullWhen(true)] out Vector2? direction,
        [NotNullWhen(true)] out MapCoordinates? targetPosition)
    {
        direction = null;
        targetPosition = _transformSystem.GetMapCoordinates(target);
        var shoverPosition = _transformSystem.GetMapCoordinates(shover);
        if (shoverPosition.MapId != targetPosition.Value.MapId)
            return false;

        // trolling is not permitted
        var delta = targetPosition.Value.Position - shoverPosition.Position;
        if (delta.LengthSquared() <= float.Epsilon)
            return false;

        direction = delta.Normalized();
        return true;
    }
}
