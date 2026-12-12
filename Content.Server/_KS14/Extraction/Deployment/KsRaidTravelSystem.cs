using Content.Shared.Buckle;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Moves a mob between the hub and a raid map, alone: off whatever it is buckled to, letting go of what it pulls
///         and let go of by whoever pulls it, so nothing comes along that was not carried.
/// </summary>
public sealed partial class KsRaidTravelSystem : EntitySystem
{
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private PullingSystem _pullingSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;
    [Dependency] private EntityQuery<PullerComponent> _pullerQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    /// <summary>
    ///     False, and the mob stays where it is, if it can't be got off what it is buckled to.
    /// </summary>
    public bool TryTravel(EntityUid mobUid, EntityCoordinates destination)
    {
        if (!TryLetGo(mobUid))
            return false;

        _transformSystem.SetCoordinates(mobUid, destination);

        // A sleeping body keeps the contacts of where it was.
        if (_physicsQuery.TryComp(mobUid, out var physics))
            _physicsSystem.WakeBody(mobUid, body: physics);

        return true;
    }

    /// <summary>
    ///     Gets the mob off whatever it is buckled to, and out of every pull, so that it can leave alone. False, and
    ///         nothing is let go of, if it can't be unbuckled.
    /// </summary>
    public bool TryLetGo(EntityUid mobUid)
    {
        if (_buckleSystem.IsBuckled(mobUid) && !_buckleSystem.TryUnbuckle(mobUid, mobUid, popup: false))
            return false;

        if (_pullableQuery.TryComp(mobUid, out var pullable) && pullable.BeingPulled)
            _pullingSystem.TryStopPull(mobUid, pullable);

        if (_pullerQuery.TryComp(mobUid, out var puller)
            && puller.Pulling is { } pulledUid
            && _pullableQuery.TryComp(pulledUid, out var pulledPullable))
        {
            _pullingSystem.TryStopPull(pulledUid, pulledPullable);
        }

        return true;
    }
}
