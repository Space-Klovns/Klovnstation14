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
///     The wireless power bus: per map, every <see cref="KsPowerBusLoadComponent"/> has power exactly while some
///         <see cref="KsPowerBusSourceComponent"/> on that map is powered. Driven by the sources' power changing,
///         never polled.
/// </summary>
/// <remarks>
///     A load is switched through its power receiver's <c>NeedsPower</c> (false while live: powered with no cable;
///         true while dead: nothing feeds it), so the power network raises the same <see cref="PowerChangedEvent"/> for
///         it as for a machine losing or regaining cable power, and everything that follows power (lights, sprites,
///         gates, generators) follows the bus with no code of its own. Never <c>PowerDisabled</c>, which belongs to
///         whatever else switches the machine (a power wire, a switch): such a machine stays off when the bus comes back.
/// </remarks>
public sealed partial class KsPowerBusSystem : SharedKsPowerBusSystem
{
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private PopupSystem _popupSystem = default!;
    [Dependency] private AudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<KsPowerBusMapComponent> _busMapQuery = default!;
    [Dependency] private EntityQuery<ApcPowerReceiverComponent> _receiverQuery = default!;

    /// <summary>
    ///     Whether the power bus of <paramref name="mapUid"/> is live.
    /// </summary>
    public bool IsLive(EntityUid mapUid)
    {
        return _busMapQuery.TryComp(mapUid, out var busMapComponent) && busMapComponent.LiveSources.Count > 0;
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

    [SubscribeLocalEvent]
    private void OnLoadMapInit(Entity<KsPowerBusLoadComponent> entity, ref MapInitEvent args)
    {
        // Nothing but the bus feeds a load: no cable, atlas or otherwise, and no battery of its own.
        RemComp<ExtensionCableReceiverComponent>(entity);
        RemComp<ApcPowerReceiverBatteryComponent>(entity);

        Apply(entity, Transform(entity).MapUid is { } mapUid && IsLive(mapUid));
    }

    private void Register(Entity<KsPowerBusSourceComponent> source)
    {
        if (source.Comp.RegisteredMap != null || Transform(source).MapUid is not { } mapUid || TerminatingOrDeleted(mapUid))
            return;

        var busMapComponent = EnsureComp<KsPowerBusMapComponent>(mapUid);
        source.Comp.RegisteredMap = mapUid;
        if (busMapComponent.LiveSources.Add(source) && busMapComponent.LiveSources.Count == 1)
            SetBus(mapUid, live: true);
    }

    private void Unregister(Entity<KsPowerBusSourceComponent> source)
    {
        if (source.Comp.RegisteredMap is not { } mapUid)
            return;

        source.Comp.RegisteredMap = null;
        if (!_busMapQuery.TryComp(mapUid, out var busMapComponent) || TerminatingOrDeleted(mapUid))
            return;

        if (busMapComponent.LiveSources.Remove(source) && busMapComponent.LiveSources.Count == 0)
            SetBus(mapUid, live: false);
    }

    private void SetBus(EntityUid mapUid, bool live)
    {
        // Every load, paused ones included: a source can leave the bus while its map is paused (deleted, or its component
        // removed), and that map's loads must be dead when it unpauses, not live until the next change.
        var loadQuery = AllEntityQuery<KsPowerBusLoadComponent, TransformComponent>();
        while (loadQuery.MoveNext(out var loadUid, out var loadComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                Apply((loadUid, loadComponent), live);
        }

        // Popups and sounds only: none for a paused map, where nobody is.
        var sourceQuery = EntityQueryEnumerator<KsPowerBusSourceComponent, TransformComponent>();
        while (sourceQuery.MoveNext(out var sourceUid, out var sourceComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid || TerminatingOrDeleted(sourceUid))
                continue;

            if ((live ? sourceComponent.OnlinePopup : sourceComponent.OfflinePopup) is { } popup)
                _popupSystem.PopupEntity(KsPopupMessage.Create(popup, ("machine", sourceUid)), sourceUid);

            _audioSystem.PlayPvs(live ? sourceComponent.OnlineSound : sourceComponent.OfflineSound, sourceUid);
        }

        var ev = new KsPowerBusChangedEvent(mapUid, live);
        RaiseLocalEvent(ref ev);
    }

    private void Apply(Entity<KsPowerBusLoadComponent> load, bool live)
    {
        // Logs a load with no receiver: nothing else would show that the bus cannot switch it.
        ApcPowerReceiverComponent? receiverComponent = null;
        if (_receiverQuery.Resolve(load.Owner, ref receiverComponent))
            _powerReceiverSystem.SetNeedsPower(load, !live, receiver: receiverComponent);
    }
}
