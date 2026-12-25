using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// Climbing into openings, travelling through the pipes behind them, and climbing out elsewhere. The travelling is
/// predicted; the server alone puts someone into the pipes and takes them out.
/// </summary>
public abstract partial class KsSharedVentCrawlingSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] protected SharedContainerSystem ContainerSystem = default!;
    [Dependency] protected SharedPopupSystem PopupSystem = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private WeldableSystem _weldableSystem = default!;
    [Dependency] protected EntityQuery<KsVentCrawlerComponent> CrawlerQuery = default!;
    [Dependency] protected EntityQuery<KsVentCrawlingComponent> CrawlingQuery = default!;
    [Dependency] protected EntityQuery<KsVentHolderComponent> HolderQuery = default!;
    [Dependency] protected EntityQuery<KsVentMapComponent> MapQuery = default!;
    [Dependency] protected EntityQuery<KsVentOpeningComponent> OpeningQuery = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsVentCrawlingComponent, KsVentMapComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var crawlingComponent, out var mapComponent, out var transformComponent))
        {
            if (!HolderQuery.HasComp(transformComponent.ParentUid))
                continue;

            var location = GetLocation((uid, crawlingComponent, mapComponent), out _);
            var position = mapComponent.Topology.GetPosition(location);
            if (Transform(transformComponent.ParentUid).LocalPosition != position)
                TransformSystem.SetLocalPosition(transformComponent.ParentUid, position);
        }
    }

    /// <summary>
    /// Where someone in the pipes is now, and whether they have come to rest.
    /// </summary>
    public KsVentLocation GetLocation(Entity<KsVentCrawlingComponent, KsVentMapComponent> entity, out bool resting)
        => GetLocation(entity, GameTiming.CurTime, out resting);

    /// <summary>
    /// Where someone in the pipes is on their current route at a given time.
    /// </summary>
    public KsVentLocation GetLocation(Entity<KsVentCrawlingComponent, KsVentMapComponent> entity, TimeSpan time, out bool resting)
    {
        var crawlingComponent = entity.Comp1;
        var distance = (float)Math.Max(0, (time - crawlingComponent.PathStart).TotalSeconds) * crawlingComponent.Speed;
        return entity.Comp2.Topology.Follow(crawlingComponent.Origin, crawlingComponent.Path, distance, out resting);
    }

    /// <summary>
    /// The outlet that someone in the pipes is resting at.
    /// </summary>
    public bool TryGetOutletHere(Entity<KsVentCrawlingComponent, KsVentMapComponent> entity, out int outlet)
    {
        outlet = -1;
        var location = GetLocation(entity, out var resting);
        if (resting)
            outlet = entity.Comp2.Outlets.FindIndex(other => entity.Comp2.Topology.IsAt(location, other.Vertex));

        return outlet >= 0;
    }

    /// <summary>
    /// Sets off towards an outlet from wherever they are now.
    /// </summary>
    public bool TryTravel(Entity<KsVentCrawlingComponent?, KsVentMapComponent?> entity, int outlet)
    {
        if (!CrawlingQuery.Resolve(entity.Owner, ref entity.Comp1, logMissing: false) ||
            !MapQuery.Resolve(entity.Owner, ref entity.Comp2, logMissing: false) ||
            outlet < 0 || outlet >= entity.Comp2.Outlets.Count ||
            !_actionBlockerSystem.CanInteract(entity, null))
            return false;

        var origin = GetLocation((entity, entity.Comp1, entity.Comp2), out _);
        var path = new List<int>();
        if (!entity.Comp2.Topology.TryFindPath(origin, entity.Comp2.Outlets[outlet].Vertex, path))
            return false;

        SetRoute((entity, entity.Comp1), origin, path, outlet);
        return true;
    }

    /// <summary>
    /// Stops them where they are now.
    /// </summary>
    public void Stop(Entity<KsVentCrawlingComponent?, KsVentMapComponent?> entity)
    {
        if (CrawlingQuery.Resolve(entity.Owner, ref entity.Comp1, logMissing: false) &&
            MapQuery.Resolve(entity.Owner, ref entity.Comp2, logMissing: false))
            SetRoute((entity, entity.Comp1), GetLocation((entity, entity.Comp1, entity.Comp2), out _), new List<int>(), null);
    }

    protected void SetRoute(Entity<KsVentCrawlingComponent> entity, KsVentLocation origin, List<int> path, int? destination)
    {
        entity.Comp.Origin = origin;
        entity.Comp.Path = path;
        entity.Comp.PathStart = GameTiming.CurTime;
        entity.Comp.Destination = destination;
        Dirty(entity);
    }

    /// <summary>
    /// Starts to climb into an opening.
    /// </summary>
    public bool TryStartEntering(Entity<KsVentCrawlerComponent?> entity, EntityUid openingUid)
    {
        if (!CrawlerQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            !CanEnter((entity, entity.Comp), openingUid))
            return false;

        return _doAfterSystem.TryStartDoAfter(new DoAfterArgs(EntityManager, entity, entity.Comp.EnterTime,
            new KsVentEnterDoAfterEvent(), entity, target: openingUid)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = true,
            DuplicateCondition = DuplicateConditions.SameEvent,
        });
    }

    /// <summary>
    /// Starts to climb out of the outlet they are at, or tells them why they cannot.
    /// </summary>
    public bool TryStartLeaving(Entity<KsVentCrawlingComponent?, KsVentMapComponent?> entity)
    {
        if (!CrawlingQuery.Resolve(entity.Owner, ref entity.Comp1, logMissing: false) ||
            !MapQuery.Resolve(entity.Owner, ref entity.Comp2, logMissing: false) ||
            !CrawlerQuery.TryComp(entity, out var crawlerComponent))
            return false;

        if (!TryGetOutletHere((entity, entity.Comp1, entity.Comp2), out var outlet))
        {
            PopupSystem.PopupEntity(KsPopupMessage.Create("ks-vent-popup-no-outlet"), entity, entity);
            return false;
        }

        if (!entity.Comp2.Outlets[outlet].Open)
        {
            PopupSystem.PopupEntity(KsPopupMessage.Create("ks-vent-popup-shut"), entity, entity);
            return false;
        }

        if (!_doAfterSystem.TryStartDoAfter(new DoAfterArgs(EntityManager, entity, crawlerComponent.LeaveTime,
            new KsVentLeaveDoAfterEvent(), entity)
        {
            NeedHand = false,
            BreakOnDamage = false,
            AttemptFrequency = AttemptFrequency.EveryTick,
            DuplicateCondition = DuplicateConditions.SameEvent,
            // Asking again leaves the climb under way instead of starting it over, so asking every tick still gets out.
            CancelDuplicate = false,
        }))
            return false;

        // At the place, as nobody outside is sent what is played from inside the pipes.
        _audioSystem.PlayPredicted(crawlerComponent.LeaveSound, GetCoordinatesAbove(entity), entity);
        return true;
    }

    /// <summary>
    /// The place on the grid above someone who is in the pipes.
    /// </summary>
    public EntityCoordinates GetCoordinatesAbove(EntityUid uid)
        => Transform(Transform(uid).ParentUid).Coordinates;

    protected bool CanEnter(Entity<KsVentCrawlerComponent> entity, EntityUid openingUid)
    {
        if (!IsOpen(openingUid) || !_mobStateSystem.IsAlive(entity) || ContainerSystem.IsEntityInContainer(entity) ||
            _buckleSystem.IsBuckled(entity) || !_actionBlockerSystem.CanInteract(entity, openingUid) ||
            !_interactionSystem.InRangeUnobstructed(entity.Owner, openingUid, entity.Comp.EnterRange))
            return false;

        var ev = new KsCanEnterVentEvent(openingUid);
        RaiseLocalEvent(entity, ref ev);
        return !ev.Cancelled;
    }

    protected bool IsOpen(EntityUid openingUid)
        => !TerminatingOrDeleted(openingUid) && !EntityManager.IsQueuedForDeletion(openingUid) &&
           OpeningQuery.HasComp(openingUid) && Transform(openingUid).Anchored && !_weldableSystem.IsWelded(openingUid);

    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<KsVentOpeningComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var userUid = args.User;
        if (!args.CanAccess || !args.CanInteract || !CrawlerQuery.TryComp(userUid, out var crawlerComponent) ||
            !CanEnter((userUid, crawlerComponent), entity))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("ks-vent-verb-enter"),
            Act = () => TryStartEntering((userUid, crawlerComponent), entity),
        });
    }

    [SubscribeLocalEvent]
    private void OnEnterDoAfter(Entity<KsVentCrawlerComponent> entity, ref KsVentEnterDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } openingUid || !CanEnter(entity, openingUid))
            return;

        args.Handled = true;
        FinishEntering(entity, openingUid);
    }

    // Setting off again, or having the outlet welded shut, breaks it off.
    [SubscribeLocalEvent]
    private void OnLeaveAttempt(Entity<KsVentCrawlingComponent> entity, ref DoAfterAttemptEvent<KsVentLeaveDoAfterEvent> args)
    {
        if (!MapQuery.TryComp(entity, out var mapComponent) ||
            !TryGetOutletHere((entity, entity.Comp, mapComponent), out var outlet) || !mapComponent.Outlets[outlet].Open)
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnLeaveDoAfter(Entity<KsVentCrawlingComponent> entity, ref KsVentLeaveDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || !MapQuery.TryComp(entity, out var mapComponent) ||
            !TryGetOutletHere((entity, entity.Comp, mapComponent), out var outlet) || !mapComponent.Outlets[outlet].Open)
            return;

        args.Handled = true;
        FinishLeaving(entity);
    }

    [SubscribeLocalEvent]
    private void OnLeaveAction(Entity<KsVentCrawlingComponent> entity, ref KsVentLeaveActionEvent args)
    {
        if (!args.Handled)
            args.Handled = TryStartLeaving((entity, entity.Comp));
    }

    [EventSubscription]
    private void OnChooseOutlet(KsVentChooseOutletEvent msg, EntitySessionEventArgs args)
    {
        // An index means something else on another map.
        if (args.SenderSession.AttachedEntity is { } uid && MapQuery.TryComp(uid, out var mapComponent) &&
            mapComponent.Revision == msg.Revision)
            TryTravel((uid, null, mapComponent), msg.Outlet);
    }

    [EventSubscription]
    private void OnStop(KsVentStopEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } uid)
            Stop(uid);
    }

    [EventSubscription]
    private void OnLeave(KsVentLeaveEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } uid)
            TryStartLeaving(uid);
    }

    /// <summary>
    /// The climb in is over. A client waits for the server, which knows the pipes.
    /// </summary>
    protected virtual void FinishEntering(Entity<KsVentCrawlerComponent> entity, EntityUid openingUid)
    {
    }

    /// <summary>
    /// The climb out is over. A client waits for the server, which knows whether there is room.
    /// </summary>
    protected virtual void FinishLeaving(Entity<KsVentCrawlingComponent> entity)
    {
    }
}
