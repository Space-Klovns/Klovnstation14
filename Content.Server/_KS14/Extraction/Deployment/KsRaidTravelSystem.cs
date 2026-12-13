using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.Buckle;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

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

    private static readonly ProtoId<KsRaidTravelEffectsPrototype> DefaultEffects = "KsRaidTravelEffectsDefault";

    /// <summary>
    ///     False, and the mob stays where it is, if it can't be let go (<see cref="TryLetGo"/>).
    /// </summary>
    /// <param name="effects">What shows at both ends; the default set if null.</param>
    public bool TryTravel(EntityUid mobUid, EntityCoordinates destination, ProtoId<KsRaidTravelEffectsPrototype>? effects = null)
    {
        if (!TryLetGo(mobUid))
            return false;

        var origin = Transform(mobUid).Coordinates;
        _transformSystem.SetCoordinates(mobUid, destination);

        // A sleeping body keeps the contacts of where it was.
        if (_physicsQuery.TryComp(mobUid, out var physicsComponent))
            _physicsSystem.WakeBody(mobUid, body: physicsComponent);

        var ev = new KsRaidTraveledEvent(mobUid, origin, destination, effects ?? DefaultEffects);
        RaiseLocalEvent(ref ev);
        return true;
    }

    /// <summary>
    ///     Gets the mob off whatever it is buckled to, and out of every pull, so that it can leave alone. False if it
    ///         can't be unbuckled, and then nothing is let go of; false too if a pull refuses to end, as then something
    ///         would come along, and whatever was let go of before stays let go of.
    /// </summary>
    public bool TryLetGo(EntityUid mobUid)
    {
        if (_buckleSystem.IsBuckled(mobUid) && !_buckleSystem.TryUnbuckle(mobUid, mobUid, popup: false))
            return false;

        if (_pullableQuery.TryComp(mobUid, out var pullableComponent)
            && pullableComponent.BeingPulled
            && !_pullingSystem.TryStopPull(mobUid, pullableComponent))
            return false;

        if (_pullerQuery.TryComp(mobUid, out var pullerComponent)
            && pullerComponent.Pulling is { } pulledUid
            && _pullableQuery.TryComp(pulledUid, out var pulledPullableComponent)
            && !_pullingSystem.TryStopPull(pulledUid, pulledPullableComponent))
            return false;

        return true;
    }
}
