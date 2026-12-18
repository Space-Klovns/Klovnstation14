using Content.Shared.Examine;
using Content.Shared._KS14.Avaria;
using Content.Shared._KS14.Examine;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Localizations;
using Content.Shared.Stacks;
using Content.Shared.UserInterface;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Avaria;

/// <summary>Shared progress for a set of ADS communications relays.</summary>
[RegisterComponent, Access(typeof(KsAvariaRelaySystem))]
public sealed partial class KsAvariaRelayNetworkComponent : Component
{
    [DataField] public int RequiredItems = 12;
    [DataField] public int AdditionalItemsPerLostRelay = 3;
    [DataField] public int MinimumRelays = 1;
    [DataField] public List<EntProtoId> ItemPool = new();
    public int Delivered;
    public int Lost;
    public bool Active;
    public bool Complete;
    public bool Failed;
    public readonly HashSet<EntityUid> Relays = new();
}

/// <summary>A relay's current request and its shared objective.</summary>
[RegisterComponent, Access(typeof(KsAvariaRelaySystem))]
public sealed partial class KsAvariaRelayComponent : Component
{
    public EntityUid? Network;
    public EntProtoId? Requested;
}

[ByRefEvent]
public readonly record struct KsAvariaRelayObjectiveCompletedEvent;
[ByRefEvent]
public readonly record struct KsAvariaRelayObjectiveFailedEvent;

public sealed partial class KsAvariaRelaySystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ContentLocalizationManager _localization = default!;
    [Dependency] private SharedStackSystem _stacks = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsAvariaRelayComponent, InteractUsingEvent>(OnInteract);
        SubscribeLocalEvent<KsAvariaRelayComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<KsAvariaRelayComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<KsAvariaRelayComponent, BeforeActivatableUIOpenEvent>(OnOpen);
        SubscribeLocalEvent<KsAvariaRelayNetworkComponent, ComponentShutdown>(OnNetworkShutdown);
    }

    public bool StartNetwork(Entity<KsAvariaRelayNetworkComponent> network, IEnumerable<EntityUid> relays)
    {
        var comp = network.Comp;
        if (comp.Active || comp.Complete || comp.Failed || comp.ItemPool.Count == 0)
            return false;
        foreach (var uid in relays)
        {
            if (!TryComp<KsAvariaRelayComponent>(uid, out var relay) || relay.Network != null || TerminatingOrDeleted(uid))
                continue;
            relay.Network = network.Owner;
            relay.Requested = _random.Pick(comp.ItemPool);
            comp.Relays.Add(uid);
        }
        comp.Active = true;
        CheckOutcome(network);
        RefreshNetwork(comp);
        return true;
    }

    public bool Submit(EntityUid uid, EntityUid item)
    {
        if (TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) ||
            !TryComp<KsAvariaRelayComponent>(uid, out var relay) || relay.Network is not { } networkUid ||
            !TryComp<KsAvariaRelayNetworkComponent>(networkUid, out var network) || !network.Active ||
            relay.Requested is not { } requested || MetaData(item).EntityPrototype?.ID != requested.Id)
            return false;
        if (TryComp<StackComponent>(item, out var stack))
        {
            if (!_stacks.TryUse((item, stack), 1))
                return false;
        }
        else
            QueueDel(item);
        network.Delivered++;
        relay.Requested = _random.Pick(network.ItemPool);
        CheckOutcome((networkUid, network));
        RefreshNetwork(network);
        return true;
    }

    private void OnInteract(Entity<KsAvariaRelayComponent> entity, ref InteractUsingEvent args)
    {
        if (!args.Handled && _power.IsPowered(entity.Owner) && Submit(entity.Owner, args.Used))
            args.Handled = true;
    }

    private void OnExamined(Entity<KsAvariaRelayComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || entity.Comp.Network is not { } uid ||
            !TryComp<KsAvariaRelayNetworkComponent>(uid, out var network) || !network.Active ||
            entity.Comp.Requested is not { } requested)
            return;
        using (args.PushKsGroup(nameof(KsAvariaRelayComponent), KsExaminePriority.State))
            args.PushMarkup(Loc.GetString("ks-avaria-relay-examine", ("item", _localization.GetLocalizedPrototypeName(_prototypes.Index(requested))),
                ("delivered", network.Delivered), ("required", network.RequiredItems + network.Lost * network.AdditionalItemsPerLostRelay)));
    }

    private void OnShutdown(Entity<KsAvariaRelayComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.Network is not { } uid || !TryComp<KsAvariaRelayNetworkComponent>(uid, out var network) ||
            !network.Active || !network.Relays.Remove(entity.Owner))
            return;
        network.Lost++;
        CheckOutcome((uid, network));
        RefreshNetwork(network);
    }

    private void OnOpen(EntityUid uid, KsAvariaRelayComponent component, BeforeActivatableUIOpenEvent args)
    {
        Refresh(uid, component);
    }

    private void OnNetworkShutdown(Entity<KsAvariaRelayNetworkComponent> entity, ref ComponentShutdown args)
    {
        foreach (var uid in entity.Comp.Relays)
        {
            if (!TryComp<KsAvariaRelayComponent>(uid, out var relay) || relay.Network != entity.Owner)
                continue;
            relay.Network = null;
            relay.Requested = null;
            Refresh(uid, relay);
        }
        entity.Comp.Relays.Clear();
    }

    private void RefreshNetwork(KsAvariaRelayNetworkComponent network)
    {
        foreach (var uid in network.Relays)
            if (TryComp<KsAvariaRelayComponent>(uid, out var relay))
                Refresh(uid, relay);
    }

    private void Refresh(EntityUid uid, KsAvariaRelayComponent relay)
    {
        if (!HasComp<UserInterfaceComponent>(uid))
            return;
        TryComp<KsAvariaRelayNetworkComponent>(relay.Network, out var network);
        _ui.SetUiState(uid, KsAvariaRelayUiKey.Key, new KsAvariaRelayUiState(relay.Requested,
            network?.Delivered ?? 0, network == null ? 0 : network.RequiredItems + network.Lost * network.AdditionalItemsPerLostRelay,
            network?.Active ?? false, network?.Complete ?? false, network?.Failed ?? false));
    }

    private void CheckOutcome(Entity<KsAvariaRelayNetworkComponent> network)
    {
        var comp = network.Comp;
        if (comp.Relays.Count < Math.Max(1, comp.MinimumRelays))
        {
            comp.Active = false;
            comp.Failed = true;
            var ev = new KsAvariaRelayObjectiveFailedEvent();
            RaiseLocalEvent(network.Owner, ref ev);
        }
        else if (comp.Delivered >= Math.Max(1, comp.RequiredItems + comp.Lost * comp.AdditionalItemsPerLostRelay))
        {
            comp.Active = false;
            comp.Complete = true;
            var ev = new KsAvariaRelayObjectiveCompletedEvent();
            RaiseLocalEvent(network.Owner, ref ev);
        }
    }
}
