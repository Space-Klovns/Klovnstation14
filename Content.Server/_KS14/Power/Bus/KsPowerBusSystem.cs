using Content.Server.Popups;
using Content.Server.Power.Components;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Server.Audio;

namespace Content.Server._KS14.Power.Bus;

/// <summary>
///     The wireless power bus: per map and channel, every <see cref="KsPowerBusLoadComponent"/> has power exactly while
///         some <see cref="KsPowerBusSourceComponent"/> of its channel on that map is powered. Driven by the sources'
///         power changing, never polled. Channel 0 is the plain bus: with no channels assigned, one bus per map.
/// </summary>
/// <remarks>
///     A load is switched through its power receiver's <c>NeedsPower</c> (false while live: powered with no cable;
///         true while dead: nothing feeds it), so the power network raises the same <see cref="PowerChangedEvent"/> for
///         it as for a machine losing or regaining cable power, and everything that follows power (lights, sprites,
///         gates, generators) follows the bus with no code of its own. Never <c>PowerDisabled</c>, which belongs to
///         whatever else switches the machine (a power wire, a switch): such a machine stays off when the bus comes back.
/// </remarks>
public sealed partial class KsPowerBusSystem : KsSharedPowerBusSystem
{
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private PopupSystem _popupSystem = default!;
    [Dependency] private AudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<KsPowerBusMapComponent> _busMapQuery = default!;
    [Dependency] private EntityQuery<ApcPowerReceiverComponent> _receiverQuery = default!;
    [Dependency] private EntityQuery<KsPowerBusLoadComponent> _loadQuery = default!;

    private readonly List<EntityUid> _loadScratch = new();

    /// <summary>
    ///     Whether the power bus of <paramref name="mapUid"/> is live on <paramref name="channel"/>.
    /// </summary>
    public bool IsLive(EntityUid mapUid, int channel = 0)
    {
        return _busMapQuery.TryComp(mapUid, out var busMapComponent)
            && busMapComponent.LiveSources.TryGetValue(channel, out var liveSources)
            && liveSources.Count > 0;
    }

    /// <summary>
    ///     Joins every load of <paramref name="mapUid"/> to its bus again, asking for each one's channel anew: for when
    ///         whatever answers <see cref="KsPowerBusGetLoadChannelEvent"/> has just learned its answers.
    /// </summary>
    public void RejoinLoads(EntityUid mapUid)
    {
        if (!_busMapQuery.TryComp(mapUid, out var busMapComponent))
            return;

        // A copy: joining moves a load out of the set and back in.
        var loadUids = new List<EntityUid>(busMapComponent.Loads);
        foreach (var loadUid in loadUids)
        {
            if (_loadQuery.TryComp(loadUid, out var loadComponent) && loadComponent.BusMap == mapUid)
                JoinBus((loadUid, loadComponent), mapUid);
        }
    }

    /// <summary>
    ///     Moves a source to <paramref name="channel"/>: what it feeds follows, if it is live now. For a source placed
    ///         by code that knows its channel, right after it spawns.
    /// </summary>
    public void SetChannel(Entity<KsPowerBusSourceComponent> source, int channel)
    {
        if (source.Comp.Channel == channel)
            return;

        var registered = source.Comp.RegisteredMap != null;
        Unregister(source);
        source.Comp.Channel = channel;
        if (registered)
            Register(source);
    }

    [SubscribeLocalEvent]
    private void OnSourcePowerChanged(Entity<KsPowerBusSourceComponent> entity, ref PowerChangedEvent args)
    {
        if (args.Powered)
            Register(entity);
        else
            Unregister(entity);
    }

    [SubscribeLocalEvent]
    private void OnSourceShutdown(Entity<KsPowerBusSourceComponent> entity, ref ComponentShutdown args)
    {
        Unregister(entity);
    }

    // EntParentChangedMessage: a source carried to another map counts on that one, if powered there.
    [SubscribeLocalEvent]
    private void OnSourceParentChanged(Entity<KsPowerBusSourceComponent> entity, ref EntParentChangedMessage args)
    {
        if (entity.Comp.RegisteredMap is not { } registeredMap || args.Transform.MapUid == registeredMap)
            return;

        Unregister(entity);
        if (_powerReceiverSystem.IsPowered(entity.Owner))
            Register(entity);
    }

    [SubscribeLocalEvent]
    private void OnLoadMapInit(Entity<KsPowerBusLoadComponent> entity, ref MapInitEvent args)
    {
        // Nothing but the bus feeds a load: no cable, atlas or otherwise, and no battery of its own.
        RemComp<ExtensionCableReceiverComponent>(entity);
        RemComp<ApcPowerReceiverBatteryComponent>(entity);

        JoinBus(entity, Transform(entity).MapUid);
    }

    /// <summary>
    ///     A load carried to another map follows that map's bus, not the one it left.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLoadParentChanged(Entity<KsPowerBusLoadComponent> entity, ref EntParentChangedMessage args)
    {
        // Before its map init it follows no bus yet; that joins it.
        if (entity.Comp.BusMap is { } busMap && args.Transform.MapUid != busMap)
            JoinBus(entity, args.Transform.MapUid);
    }

    [SubscribeLocalEvent]
    private void OnLoadShutdown(Entity<KsPowerBusLoadComponent> entity, ref ComponentShutdown args)
    {
        LeaveBus(entity);
    }

    private void JoinBus(Entity<KsPowerBusLoadComponent> load, EntityUid? mapUid)
    {
        LeaveBus(load);
        if (mapUid is not { } joinedMapUid || TerminatingOrDeleted(joinedMapUid))
        {
            // Off every map (nullspace): nothing feeds it.
            Apply(load, live: false);
            return;
        }

        // Starts from the load's own channel; whatever answers may move it.
        var channelEvent = new KsPowerBusGetLoadChannelEvent(load, joinedMapUid, load.Comp.Channel);
        RaiseLocalEvent(ref channelEvent);

        load.Comp.BusMap = joinedMapUid;
        load.Comp.BusChannel = channelEvent.Channel;
        EnsureComp<KsPowerBusMapComponent>(joinedMapUid).Loads.Add(load);
        Apply(load, IsLive(joinedMapUid, channelEvent.Channel));
    }

    private void LeaveBus(Entity<KsPowerBusLoadComponent> load)
    {
        if (load.Comp.BusMap is not { } busMap)
            return;

        load.Comp.BusMap = null;
        if (_busMapQuery.TryComp(busMap, out var busMapComponent))
            busMapComponent.Loads.Remove(load);
    }

    private void Register(Entity<KsPowerBusSourceComponent> source)
    {
        if (source.Comp.RegisteredMap != null || Transform(source).MapUid is not { } mapUid || TerminatingOrDeleted(mapUid))
            return;

        var busMapComponent = EnsureComp<KsPowerBusMapComponent>(mapUid);
        source.Comp.RegisteredMap = mapUid;
        if (!busMapComponent.LiveSources.TryGetValue(source.Comp.Channel, out var liveSources))
        {
            liveSources = new HashSet<EntityUid>();
            busMapComponent.LiveSources[source.Comp.Channel] = liveSources;
        }

        if (liveSources.Add(source) && liveSources.Count == 1)
            SetBus((mapUid, busMapComponent), source.Comp.Channel, live: true);
    }

    private void Unregister(Entity<KsPowerBusSourceComponent> source)
    {
        if (source.Comp.RegisteredMap is not { } mapUid)
            return;

        source.Comp.RegisteredMap = null;
        if (!_busMapQuery.TryComp(mapUid, out var busMapComponent) || TerminatingOrDeleted(mapUid))
            return;

        var channel = source.Comp.Channel;
        if (!busMapComponent.LiveSources.TryGetValue(channel, out var liveSources) || !liveSources.Remove(source) || liveSources.Count > 0)
            return;

        busMapComponent.LiveSources.Remove(channel);
        SetBus((mapUid, busMapComponent), channel, live: false);
    }

    private void SetBus(Entity<KsPowerBusMapComponent> map, int channel, bool live)
    {
        var mapUid = map.Owner;

        // The map's loads only, paused ones included: a source can leave the bus while its map is paused (deleted, or
        // its component removed), and that map's loads must be dead when it unpauses, not live until the next change.
        // Through a copy, as switching a load is free to move it.
        _loadScratch.Clear();
        _loadScratch.AddRange(map.Comp.Loads);
        foreach (var loadUid in _loadScratch)
        {
            if (_loadQuery.TryComp(loadUid, out var loadComponent) && loadComponent.BusMap == mapUid && loadComponent.BusChannel == channel)
                Apply((loadUid, loadComponent), live);
        }

        _loadScratch.Clear();

        // Popups and sounds only: none for a paused map, where nobody is.
        var sourceQuery = EntityQueryEnumerator<KsPowerBusSourceComponent, TransformComponent>();
        while (sourceQuery.MoveNext(out var sourceUid, out var sourceComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid || sourceComponent.Channel != channel || TerminatingOrDeleted(sourceUid))
                continue;

            if ((live ? sourceComponent.OnlinePopup : sourceComponent.OfflinePopup) is { } popup)
                _popupSystem.PopupEntity(KsPopupMessage.Create(popup, ("machine", sourceUid)), sourceUid);

            _audioSystem.PlayPvs(live ? sourceComponent.OnlineSound : sourceComponent.OfflineSound, sourceUid);
        }

        var ev = new KsPowerBusChangedEvent(mapUid, live, channel);
        RaiseLocalEvent(ref ev);
    }

    private void Apply(Entity<KsPowerBusLoadComponent> load, bool live)
    {
        // A load with no receiver has nothing the bus can switch; not an error while the component is being added
        // on its own (the entity test adds every component to a bare entity).
        ApcPowerReceiverComponent? receiverComponent = null;
        if (_receiverQuery.Resolve(load.Owner, ref receiverComponent, logMissing: false))
            _powerReceiverSystem.SetNeedsPower(load, !live, receiver: receiverComponent);
    }
}
