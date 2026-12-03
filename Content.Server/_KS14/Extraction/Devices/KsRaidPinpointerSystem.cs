using System.Numerics;
using Content.Server._KS14.Extraction.Events;
using Content.Server.Pinpointer;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.Interaction;
using Content.Shared.Pinpointer;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     Aims the beacon locator at the nearest live extraction beacon on its own map, null where there is none: in the
///         hub, or after the raid has closed. Upstream's pinpointer keeps no target of its own for this (its component
///         name is unset), so this picks it, on the moment a locator is switched on or a raid opens or closes, and
///         every <see cref="KsRaidPinpointerComponent.RetargetInterval"/> besides, because the nearest beacon changes
///         as the holder walks. Not predicted: upstream's pinpointer is the server's, arrow and all.
/// </summary>
public sealed partial class KsRaidPinpointerSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private PinpointerSystem _pinpointerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     After upstream's toggle, which handles the use: a locator just switched on looks at once.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(PinpointerSystem)])]
    private void OnActivate(Entity<KsRaidPinpointerComponent> entity, ref ActivateInWorldEvent args)
    {
        entity.Comp.NextRetarget = TimeSpan.Zero;
    }

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        RetargetAllNow();
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        RetargetAllNow();
    }

    [SubscribeLocalEvent]
    private void OnRaidEnded(ref KsRaidEndedEvent args)
    {
        RetargetAllNow();
    }

    /// <summary>
    ///     The beacons' own state follows the same events, so the look is left to the next update, after they have
    ///         all had it.
    /// </summary>
    private void RetargetAllNow()
    {
        var query = EntityQueryEnumerator<KsRaidPinpointerComponent>();
        while (query.MoveNext(out var pinpointerComponent))
        {
            pinpointerComponent.NextRetarget = TimeSpan.Zero;
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<KsRaidPinpointerComponent, PinpointerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var locatorComponent, out var pinpointerComponent, out var transformComponent))
        {
            if (!pinpointerComponent.IsActive || now < locatorComponent.NextRetarget)
                continue;

            locatorComponent.NextRetarget = now + locatorComponent.RetargetInterval;
            _pinpointerSystem.SetTarget((uid, pinpointerComponent), FindNearestLiveBeacon(transformComponent));
        }
    }

    private EntityUid? FindNearestLiveBeacon(TransformComponent locatorTransform)
    {
        var locatorPosition = _transformSystem.GetWorldPosition(locatorTransform);
        EntityUid? nearestUid = null;
        var nearestDistance = float.MaxValue;

        var query = EntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out var pointComponent, out var pointTransform))
        {
            if (!pointComponent.Live || pointTransform.MapID != locatorTransform.MapID)
                continue;

            var distance = Vector2.DistanceSquared(_transformSystem.GetWorldPosition(pointTransform), locatorPosition);
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            nearestUid = pointUid;
        }

        return nearestUid;
    }
}
