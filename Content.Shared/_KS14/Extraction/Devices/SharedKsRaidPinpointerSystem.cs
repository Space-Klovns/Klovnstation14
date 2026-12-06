using System.Numerics;
using Content.Shared.Pinpointer;
using Robust.Shared.Map;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     The beacon locator's shared side: the networked list of live beacons, and picking the nearest of them. The
///         server keeps the list and the pinpointer's target; the client drives the arrow from the list.
/// </summary>
public abstract partial class SharedKsRaidPinpointerSystem : EntitySystem
{
    [Dependency] protected SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     The locator is on <paramref name="carrierUid"/>: in a hand, a slot or a bag they carry.
    /// </summary>
    protected bool IsCarriedBy(EntityUid locatorUid, EntityUid carrierUid)
    {
        return locatorUid != carrierUid && _transformSystem.ContainsEntity(carrierUid, locatorUid);
    }

    /// <summary>
    ///     Networks where the live beacons are, if that changed.
    /// </summary>
    protected void SetLiveBeacons(Entity<KsRaidPinpointerComponent> locator, List<MapCoordinates> liveBeacons)
    {
        if (locator.Comp.LiveBeacons.Count == liveBeacons.Count && !locator.Comp.LiveBeacons.Exists(beacon => !liveBeacons.Contains(beacon)))
            return;

        locator.Comp.LiveBeacons = new List<MapCoordinates>(liveBeacons);
        Dirty(locator);
    }

    /// <summary>
    ///     The way from <paramref name="position"/> to the nearest live beacon on <paramref name="mapId"/>, if there is
    ///         one.
    /// </summary>
    protected static bool TryGetNearestBeacon(KsRaidPinpointerComponent locatorComponent, MapId mapId, Vector2 position, out Vector2 direction)
    {
        direction = default;
        var nearestDistance = float.MaxValue;
        foreach (var beacon in locatorComponent.LiveBeacons)
        {
            if (beacon.MapId != mapId)
                continue;

            var offset = beacon.Position - position;
            var distance = offset.LengthSquared();
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            direction = offset;
        }

        return nearestDistance < float.MaxValue;
    }

    /// <summary>
    ///     How far off the target is, by the pinpointer's own bands, as the server's pinpointer reckons it.
    /// </summary>
    protected static Distance GetDistance(PinpointerComponent pinpointerComponent, Vector2 direction)
    {
        var distance = direction.Length();
        if (distance <= pinpointerComponent.ReachedDistance)
            return Distance.Reached;

        if (distance <= pinpointerComponent.CloseDistance)
            return Distance.Close;

        return distance <= pinpointerComponent.MediumDistance ? Distance.Medium : Distance.Far;
    }
}
