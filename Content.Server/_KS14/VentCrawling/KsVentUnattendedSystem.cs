using System.Linq;
using Content.Shared._KS14.VentCrawling;
using Content.Shared.DoAfter;
using Robust.Shared.Player;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Brings out crawlers whose player left them in the pipes, where no NPC could find its way and nobody could reach them.
/// </summary>
public sealed partial class KsVentUnattendedSystem : EntitySystem
{
    [Dependency] private KsVentCrawlingSystem _crawlingSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;

    [Dependency] private EntityQuery<DoAfterComponent> _doAfterQuery = default!;

    [SubscribeLocalEvent]
    private void OnPlayerDetached(Entity<KsVentTravellerComponent> entity, ref PlayerDetachedEvent args)
    {
        // Deleting a player's mob detaches them too.
        if (!TerminatingOrDeleted(entity))
            EnsureComp<KsVentUnattendedComponent>(entity);
    }

    /// <summary>
    /// Nobody is there to go in any more.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEnteringPlayerDetached(Entity<KsVentCrawlerComponent> entity, ref PlayerDetachedEvent args)
    {
        if (TerminatingOrDeleted(entity) || !_doAfterQuery.TryComp(entity, out var doAfterComponent))
            return;

        foreach (var doAfter in doAfterComponent.DoAfters.Values.ToArray())
        {
            if (doAfter.Args.Event is KsVentEnterDoAfterEvent)
                _doAfterSystem.Cancel(doAfter.Id, doAfterComponent);
        }
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(Entity<KsVentUnattendedComponent> entity, ref PlayerAttachedEvent args)
        => RemCompDeferred<KsVentUnattendedComponent>(entity);

    [SubscribeLocalEvent]
    private void OnMapShutdown(Entity<KsVentMapComponent> entity, ref ComponentShutdown args)
        => RemCompDeferred<KsVentUnattendedComponent>(entity);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsVentUnattendedComponent, KsVentCrawlingComponent, KsVentMapComponent>();
        while (query.MoveNext(out var uid, out _, out var crawlingComponent, out var mapComponent))
        {
            var location = _crawlingSystem.GetLocation((uid, crawlingComponent, mapComponent), out var resting);
            if (!resting)
                continue;

            if (_crawlingSystem.TryGetOutletHere((uid, crawlingComponent, mapComponent), out var here) && mapComponent.Outlets[here].Open)
                _crawlingSystem.TryStartLeaving((uid, crawlingComponent, mapComponent));
            else if (TryGetNearestOpenOutlet(mapComponent, location, out var outlet))
                _crawlingSystem.TryTravel((uid, crawlingComponent, mapComponent), outlet);
        }
    }

    private static bool TryGetNearestOpenOutlet(KsVentMapComponent mapComponent, KsVentLocation location, out int nearest)
    {
        nearest = -1;
        var best = float.PositiveInfinity;
        var position = mapComponent.Topology.GetPosition(location);
        for (var i = 0; i < mapComponent.Outlets.Count; i++)
        {
            var distance = (mapComponent.Topology.GetPosition(mapComponent.Outlets[i].Vertex) - position).LengthSquared();
            if (!mapComponent.Outlets[i].Open || distance >= best)
                continue;

            best = distance;
            nearest = i;
        }

        return nearest >= 0;
    }
}
