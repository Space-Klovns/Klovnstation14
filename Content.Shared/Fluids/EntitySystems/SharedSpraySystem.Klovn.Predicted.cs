using System.Numerics;
using Content.Shared._KS14.Fluids;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared.Gravity;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Timing;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared.Fluids.EntitySystems;

/// <summary>
///     Spraying, moved here from the server's <c>SpraySystem</c> so that the sprayer's client predicts it. A spray its
///         player's own click or activation makes is a user-mode predicted spawn
///         (<see cref="KsSharedPredictedSpawnSystem"/>): that client keeps its own vapors, and the server's are hidden
///         from it. Anything else (a verb, an action, a test) sprays the server's vapors alone.
/// </summary>
public abstract partial class SharedSpraySystem
{
    [Dependency] private SharedGravitySystem _gravitySystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private UseDelaySystem _useDelaySystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private SharedVaporSystem _vaporSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private KsSharedPredictedSpawnSystem _predictedSpawnSystem = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     Pushes the grid the sprayer stands on away from the spray. The server's alone: grids are not predicted.
    /// </summary>
    protected virtual void KsPushGrid(EntityUid gridUid, Vector2 impulse, Vector2 localPosition)
    {
    }

    [SubscribeLocalEvent]
    private void OnActivateInWorld(Entity<SprayComponent> entity, ref UserActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var targetMapPos = _transformSystem.GetMapCoordinates(Transform(args.Target));

        KsSpray(entity, targetMapPos, args.User, predictingUser: args.User);
    }

    [SubscribeLocalEvent]
    private void OnAfterInteract(Entity<SprayComponent> entity, ref AfterInteractEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var clickPos = _transformSystem.ToMapCoordinates(args.ClickLocation);

        KsSpray(entity, clickPos, args.User, predictingUser: args.User);
    }

    private void KsSpray(Entity<SprayComponent> entity, EntityUid? user)
    {
        var xform = Transform(entity);
        var throwing = xform.LocalRotation.ToWorldVec() * entity.Comp.SprayDistance;
        var direction = xform.Coordinates.Offset(throwing);

        KsSpray(entity, _transformSystem.ToMapCoordinates(direction), user, predictingUser: null);
    }

    /// <param name="predictingUser">
    ///     The entity whose client predicts this spray, when it is that player's own click or activation, so that their
    ///         vapors are their client's kept copies. Null for anything their client does not run as well.
    /// </param>
    private void KsSpray(Entity<SprayComponent> entity, MapCoordinates mapcoord, EntityUid? user, EntityUid? predictingUser)
    {
        if (!_solutionContainerSystem.TryGetSolution(entity.Owner, entity.Comp.Solution, out var solutionEntity, out var solution) ||
            !KsCanSpray(entity, solution, user) ||
            !KsSprayFan.TryAim(entity.Comp, _transformSystem.GetMapCoordinates(entity), mapcoord.Position, solution.Volume, out var fan))
        {
            return;
        }

        for (var i = 0; i < fan.Count; i++)
        {
            var path = fan.GetPath(i);
            KsSprayVapor(entity, solutionEntity.Value, path, user, predictingUser);
            KsPushSprayer(entity, path.Rotation.ToVec());
        }

        _audioSystem.PlayPredicted(entity.Comp.SpraySound, entity, predictingUser, entity.Comp.SpraySound.Params.WithVariation(0.125f));

        _useDelaySystem.TryResetDelay(entity);
    }

    /// <summary>
    ///     Whether nothing stops <paramref name="entity"/> from spraying now, telling <paramref name="user"/> if they are
    ///         to know what does.
    /// </summary>
    private bool KsCanSpray(Entity<SprayComponent> entity, Solution solution, EntityUid? user)
    {
        var ev = new SprayAttemptEvent(user);
        RaiseLocalEvent(entity, ref ev);
        if (ev.Cancelled)
        {
            if (ev.CancelPopupMessage != null && user != null)
                _popupSystem.PopupEntity(KsPopupMessage.Create(ev.CancelPopupMessage), entity.Owner, user.Value);
            return false;
        }

        if (_useDelaySystem.IsDelayed((entity, null)))
            return false;

        if (solution.Volume > 0)
            return true;

        if (user != null)
            _popupSystem.PopupEntity(KsPopupMessage.Create(entity.Comp.SprayEmptyPopupMessage, ("entity", entity)), entity.Owner, user.Value);
        return false;
    }

    /// <summary>
    ///     Sends one vapor, with its share of <paramref name="solutionEntity"/>, along <paramref name="path"/>.
    /// </summary>
    private void KsSprayVapor(Entity<SprayComponent> entity,
        Entity<SolutionComponent> solutionEntity,
        KsSprayPath path,
        EntityUid? user,
        EntityUid? predictingUser)
    {
        var vaporUid = _predictedSpawnSystem.PredictedSpawn(entity.Comp.SprayedPrototype, path.Start, user: predictingUser);
        var vaporTransform = Transform(vaporUid);

        _transformSystem.SetWorldRotation(vaporTransform, path.Rotation);
        _vaporSystem.TryAddSolution(vaporUid, solutionEntity, entity.Comp.TransferAmount / entity.Comp.VaporAmount);

        // the direction is defined in world-coordinates, not local coordinates
        _vaporSystem.Start(vaporUid,
            vaporTransform,
            path.Rotation.ToVec() * path.Length,
            entity.Comp.SprayVelocity,
            path.Target,
            path.Length / entity.Comp.SprayVelocity,
            user,
            predicted: predictingUser != null);
    }

    /// <summary>
    ///     Pushes whoever holds <paramref name="entity"/>, or it if nobody does, back from a vapor sent
    ///         <paramref name="direction"/>: them if they float, or else the grid they stand on.
    /// </summary>
    private void KsPushSprayer(Entity<SprayComponent> entity, Vector2 direction)
    {
        var pushedUid = entity.Owner;
        if (_containerSystem.TryGetOuterContainer(entity, Transform(entity), out var container))
            pushedUid = container.Owner;

        if (!_physicsQuery.TryComp(pushedUid, out var physicsComponent))
            return;

        var impulse = -direction * entity.Comp.PushbackAmount;
        if (_gravitySystem.IsWeightless(pushedUid))
        {
            _physicsSystem.ApplyLinearImpulse(pushedUid, impulse, body: physicsComponent);
            return;
        }

        // apply both linear and angular momentum depending on the player position
        var pushedTransform = Transform(pushedUid);
        if (pushedTransform.GridUid is { } gridUid && gridUid == pushedTransform.ParentUid)
            KsPushGrid(gridUid, impulse, pushedTransform.LocalPosition);
    }
}
