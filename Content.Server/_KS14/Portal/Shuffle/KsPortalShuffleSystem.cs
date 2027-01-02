using Content.Shared._KS14.Portal;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Portal.Shuffle;

/// <summary>
///     Every so often changes the links between the doorways of a map with <see cref="KsPortalShuffleComponent"/>,
///         only among links of which neither end could be noticed changing (<see cref="KsPortalQuietSystem"/>).
///         A paused map, or one nobody sees, keeps its links.
/// </summary>
public sealed partial class KsPortalShuffleSystem : EntitySystem
{
    /// <summary>
    ///     How soon to look again when nothing could be changed, so that a busy map still shifts.
    /// </summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private KsPortalLinkSystem _portalLinkSystem = default!;
    [Dependency] private KsPortalQuietSystem _portalQuietSystem = default!;
    [Dependency] private LinkedEntitySystem _linkedEntitySystem = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsPortalShuffleComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.NextShuffle = _gameTiming.CurTime + NextInterval(entity.Comp);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsPortalShuffleComponent>();
        while (query.MoveNext(out var mapUid, out var shuffleComponent))
        {
            if (_gameTiming.CurTime < shuffleComponent.NextShuffle)
                continue;

            var delay = TryShuffle((mapUid, shuffleComponent)) ? NextInterval(shuffleComponent) : RetryDelay;
            shuffleComponent.NextShuffle = _gameTiming.CurTime + delay;
        }
    }

    private TimeSpan NextInterval(KsPortalShuffleComponent component)
    {
        return _robustRandom.Next(component.MinInterval, component.MaxInterval);
    }

    /// <summary>
    ///     Changes the map's links if anyone is there and something may be changed.
    /// </summary>
    /// <returns>False if it is worth trying again soon.</returns>
    private bool TryShuffle(Entity<KsPortalShuffleComponent> map)
    {
        var eyes = _portalQuietSystem.GatherEyes(map.Comp.CrossingLead);
        var mapId = Transform(map.Owner).MapID;
        if (!eyes.Exists(eye => eye.Coordinates.MapId == mapId))
            return true;

        var links = GatherLinks(map.Owner);
        WarnOfUnpairableLink(map, links);
        var movingPortals = _portalQuietSystem.GatherMovingPortals();
        var quietLinks = links.FindAll(link => !link.Fixed
            && _portalQuietSystem.IsQuiet(link.First.Uid, map.Comp.Margin, eyes, movingPortals)
            && _portalQuietSystem.IsQuiet(link.Second.Uid, map.Comp.Margin, eyes, movingPortals));

        if (!KsPortalShufflePlanner.TryPlan(links, quietLinks, _robustRandom, out var newLinks))
            return false;

        // All in one go: a doorway whose old partner has been taken has no link until its own turn.
        foreach (var link in newLinks)
            _portalLinkSystem.TryLinkExclusive(link.First.Uid, link.Second.Uid);

        return true;
    }

    /// <summary>
    ///     Says, once for the map, that a link not marked as fixed will never be changed all the same.
    /// </summary>
    private void WarnOfUnpairableLink(Entity<KsPortalShuffleComponent> map, List<KsShuffleLink> links)
    {
        if (map.Comp.WarnedOfUnpairableLink)
            return;

        var index = links.FindIndex(link => !link.Fixed && !KsPortalShufflePlanner.IsPairing(link));
        if (index < 0)
            return;

        map.Comp.WarnedOfUnpairableLink = true;
        Log.Warning($"{ToPrettyString(map.Owner)}: the link of {ToPrettyString(links[index].First.Uid)} and {ToPrettyString(links[index].Second.Uid)} is never shuffled, as its ends are on one side or of different widths.");
    }

    /// <summary>
    ///     The links between two shuffled doorways of the map. Any other portal is none of this system's business.
    /// </summary>
    private List<KsShuffleLink> GatherLinks(EntityUid mapUid)
    {
        var doorways = new Dictionary<EntityUid, (KsShuffleDoorway Doorway, bool Fixed)>();
        var query = AllEntityQuery<KsShuffledDoorwayComponent, KsPortalViewComponent, TransformComponent>();
        while (query.MoveNext(out var doorwayUid, out var doorwayComponent, out var viewComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid)
                continue;

            var doorway = new KsShuffleDoorway(doorwayUid, doorwayComponent.Room, doorwayComponent.RoomAhead, viewComponent.Width);
            doorways.Add(doorwayUid, (doorway, doorwayComponent.Fixed));
        }

        var links = new List<KsShuffleLink>();
        foreach (var (doorwayUid, (doorway, isFixed)) in doorways)
        {
            // Each link is met from both ends, and listed from the lower one.
            if (!_linkedEntitySystem.GetLink(doorwayUid, out var linkedUid)
                || doorwayUid.Id > linkedUid.Value.Id
                || !doorways.TryGetValue(linkedUid.Value, out var linked))
                continue;

            links.Add(new KsShuffleLink(doorway, linked.Doorway, isFixed || linked.Fixed));
        }

        return links;
    }
}
