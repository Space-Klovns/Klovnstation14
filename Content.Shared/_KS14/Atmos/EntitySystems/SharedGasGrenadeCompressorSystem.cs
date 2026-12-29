using Content.Shared.Power;
using Content.Shared._KS14.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Emag.Systems;
using Content.Shared.Materials;
using Content.Shared.Trigger;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Trigger.Components.Triggers;
using JetBrains.Annotations;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Atmos.EntitySystems;

[UsedImplicitly]
public abstract partial class SharedGasGrenadeCompressorSystem : EntitySystem
{
    [Dependency] private ISerializationManager _serializationManager = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private EmagSystem _emagSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private SharedMaterialStorageSystem _materialStorageSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [Dependency] protected EntityQuery<ReleaseGasOnTriggerComponent> ReleaseGasOnTriggerQuery = default!;
    [Dependency] private EntityQuery<MaterialStorageComponent> _materialStorageQuery = default!;

    private static readonly EntProtoId AirGrenadeId = "AirGrenade";

    /// <summary>
    ///     How much of the compressor's material rearming a grenade takes.
    /// </summary>
    private const int RearmMaterialCost = 1000;

    /// <summary>
    ///     The volume, in litres, of a rearmed grenade.
    /// </summary>
    private const float GrenadeVolume = 1000f;

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<GasGrenadeCompressorComponent> entity, ref PowerChangedEvent args)
    {
        var wasActive = entity.Comp.Active;

        entity.Comp.Active = entity.Comp.Enabled && args.Powered;
        DirtyField(entity!, nameof(entity.Comp.Active));

        if (wasActive != entity.Comp.Active)
        {
            _appearanceSystem.SetData(entity.Owner, GasGrenadeCompressorVisuals.Active, entity.Comp.Active);
            UpdateUserInterface(entity);
        }
    }

    [SubscribeLocalEvent]
    private void OnEntInsertedIntoContainer(Entity<GasGrenadeCompressorComponent> entity, ref EntInsertedIntoContainerMessage args)
    {
        if (entity.Comp.InsertedUid is { })
            return;

        if (!_itemSlotsSystem.TryGetSlot(entity.Owner, entity.Comp.SlotName, out var slot)
            || slot.ContainerSlot != args.Container)
            return;

        entity.Comp.InsertedUid = args.Entity;
        DirtyField(entity!, nameof(entity.Comp.InsertedUid));
        UpdateUserInterface(entity);
    }

    [SubscribeLocalEvent]
    private void OnEntRemovedFromContainer(Entity<GasGrenadeCompressorComponent> entity, ref EntRemovedFromContainerMessage args)
    {
        if (entity.Comp.InsertedUid is not { })
            return;

        if (!_itemSlotsSystem.TryGetSlot(entity.Owner, entity.Comp.SlotName, out var slot)
            || slot.ContainerSlot != args.Container)
            return;

        entity.Comp.InsertedUid = null;
        DirtyField(entity!, nameof(entity.Comp.InsertedUid));
        UpdateUserInterface(entity);
    }

    protected void UpdateUserInterface(Entity<GasGrenadeCompressorComponent> entity)
    {
        // A window that opens is sent the state then, see the server system.
        if (!TryComp<UserInterfaceComponent>(entity.Owner, out var userInterfaceComponent) ||
            !_userInterfaceSystem.IsUiOpen((entity.Owner, userInterfaceComponent), GasGrenadeCompressorUiKey.Key))
            return;

        var hasGrenade = false;
        var grenadePressure = 0f;
        var isSpent = false;

        if (entity.Comp.InsertedUid is { } grenadeUid)
        {
            hasGrenade = true;
            if (ReleaseGasOnTriggerQuery.TryGetComponent(grenadeUid, out var releaseComp))
                grenadePressure = releaseComp.Air?.Pressure ?? 0;
            else
                isSpent = true;
        }

        var steelAmount = 0;
        if (_materialStorageQuery.TryGetComponent(entity, out var materialStorageComponent))
            steelAmount = _materialStorageSystem.GetMaterialAmount(entity.Owner, entity.Comp.Material, component: materialStorageComponent);

        var state = new GasGrenadeCompressorBoundUserInterfaceState(entity.Comp.TargetPressure, entity.Comp.Enabled, hasGrenade, grenadePressure, isSpent, steelAmount);
        _userInterfaceSystem.SetUiState((entity.Owner, userInterfaceComponent), GasGrenadeCompressorUiKey.Key, state);
    }

    [SubscribeLocalEvent]
    private void OnChangeTargetPressure(Entity<GasGrenadeCompressorComponent> entity, ref GasGrenadeCompressorChangeTargetPressureMessage args)
    {
        entity.Comp.TargetPressure = Math.Clamp(args.TargetPressure, 0, entity.Comp.MaxTargetPressure);
        DirtyField(entity!, nameof(entity.Comp.TargetPressure));

        UpdateUserInterface(entity);
    }

    [SubscribeLocalEvent]
    private void OnToggle(Entity<GasGrenadeCompressorComponent> entity, ref GasGrenadeCompressorToggleMessage args)
    {
        entity.Comp.Enabled = args.Enabled;
        entity.Comp.Active = args.Enabled && _powerReceiverSystem.IsPowered(entity.Owner);

        DirtyField(entity!, nameof(entity.Comp.Enabled));
        DirtyField(entity!, nameof(entity.Comp.Active));

        _appearanceSystem.SetData(entity.Owner, GasGrenadeCompressorVisuals.Active, entity.Comp.Active);

        UpdateUserInterface(entity);
    }

    [SubscribeLocalEvent]
    private void OnRearm(Entity<GasGrenadeCompressorComponent> entity, ref GasGrenadeCompressorRearmMessage args)
    {
        if (!_itemSlotsSystem.TryGetSlot(entity.Owner, entity.Comp.SlotName, out var slot) || slot.Item is not { } grenadeUid)
            return;

        if (ReleaseGasOnTriggerQuery.HasComponent(grenadeUid) ||
            HasComp<ActiveTimerTriggerComponent>(grenadeUid))
            return; // Not spent

        if (!_materialStorageQuery.TryGetComponent(entity, out var materialStorageComponent) ||
            _materialStorageSystem.GetMaterialAmount(entity.Owner, entity.Comp.Material, materialStorageComponent) < RearmMaterialCost)
            return; // Not enough steel

        _materialStorageSystem.TryChangeMaterialAmount(entity.Owner, entity.Comp.Material, -RearmMaterialCost, materialStorageComponent);

        // Reset visuals to default
        _appearanceSystem.RemoveData(grenadeUid, ReleaseGasOnTriggerVisuals.Key);
        _appearanceSystem.SetData(grenadeUid, TriggerVisuals.VisualState, TriggerVisualState.Unprimed);

        if (ProtoMan.TryIndex(AirGrenadeId, out var grenadePrototype))
            RearmFromPrototype(grenadeUid, grenadePrototype);
        else
            RearmWithDefaults(grenadeUid);

        UpdateUserInterface(entity);
    }

    /// <summary>
    ///     Gives a spent grenade back what going off took from it, as <paramref name="grenadePrototype"/> has it but with
    ///         no gas in it.
    /// </summary>
    private void RearmFromPrototype(EntityUid grenadeUid, EntityPrototype grenadePrototype)
    {
        RestoreComponent<ReleaseGasOnTriggerComponent>(grenadeUid, grenadePrototype, release =>
        {
            release.Active = false;
            release.StartingTotalMoles = 0;
            if (release.Air != null)
            {
                release.Air.Clear();
                release.Air.Volume = GrenadeVolume;
            }
        });
        RestoreComponent<TriggerOnUseComponent>(grenadeUid, grenadePrototype);
        RestoreComponent<TimerTriggerComponent>(grenadeUid, grenadePrototype);
        RestoreComponent<RemoveComponentsOnTriggerComponent>(grenadeUid, grenadePrototype, remove => remove.Triggered = false);
    }

    /// <summary>
    ///     Makes the grenade's <typeparamref name="T"/> a copy of the prototype's, changed by <paramref name="adjust"/>,
    ///         adding it if the grenade has none. Does nothing if the prototype has none.
    /// </summary>
    private void RestoreComponent<T>(EntityUid grenadeUid, EntityPrototype grenadePrototype, Action<T>? adjust = null)
        where T : Component, new()
    {
        if (!grenadePrototype.TryGetComponent<T>(out var prototypeComponent, Factory))
            return;

        var restored = _serializationManager.CreateCopy(prototypeComponent, notNullableOverride: true);
        adjust?.Invoke(restored);

        if (TryComp<T>(grenadeUid, out var existingComponent))
        {
            _serializationManager.CopyTo(restored, ref existingComponent, notNullableOverride: true);
            Dirty(grenadeUid, existingComponent);
            return;
        }

        AddComp(grenadeUid, restored);
        Dirty(grenadeUid, restored);
    }

    /// <summary>
    ///     Rearms a grenade without <see cref="AirGrenadeId"/> to go by.
    /// </summary>
    private void RearmWithDefaults(EntityUid grenadeUid)
    {
        var release = EnsureComp<ReleaseGasOnTriggerComponent>(grenadeUid);
        release.Active = false;
        release.StartingTotalMoles = 0;
        release.KeysIn = new() { "timer" };
        release.Air ??= new GasMixture(GrenadeVolume);
        Dirty(grenadeUid, release);

        EnsureComp<TriggerOnUseComponent>(grenadeUid);
        var timer = EnsureComp<TimerTriggerComponent>(grenadeUid);
        timer.Delay = TimeSpan.FromSeconds(3);
        Dirty(grenadeUid, timer);
    }

    [SubscribeLocalEvent]
    private void OnEmagged(Entity<GasGrenadeCompressorComponent> entity, ref GotEmaggedEvent args)
    {
        // Only what opens it to more gases, and only the once: anything else would spend a charge on nothing.
        if (!_emagSystem.CompareFlag(args.Type, EmagType.Interaction) ||
            _emagSystem.CheckFlag(entity.Owner, EmagType.Interaction))
            return;

        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnMaterialAmountChanged(Entity<GasGrenadeCompressorComponent> entity, ref MaterialAmountChangedEvent args)
    {
        UpdateUserInterface(entity);
    }
}
