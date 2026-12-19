using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     Turns continuous sounds on and off from YAML: while toggled on (<see cref="KsContinuousSoundOnToggleComponent"/>)
///         or while powered (<see cref="KsContinuousSoundOnPoweredComponent"/>).
/// </summary>
public sealed partial class KsContinuousSoundTriggerSystem : EntitySystem
{
    [Dependency] private KsSharedContinuousSoundSystem _continuousSoundSystem = default!;
    [Dependency] private ItemToggleSystem _itemToggleSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;

    [SubscribeLocalEvent]
    private void OnToggleMapInit(Entity<KsContinuousSoundOnToggleComponent> entity, ref MapInitEvent args)
    {
        _continuousSoundSystem.SetActive(entity, entity.Comp.Sound, _itemToggleSystem.IsActivated(entity.Owner));
    }

    [SubscribeLocalEvent]
    private void OnToggled(Entity<KsContinuousSoundOnToggleComponent> entity, ref ItemToggledEvent args)
    {
        _continuousSoundSystem.SetActive(entity, entity.Comp.Sound, args.Activated);
    }

    [SubscribeLocalEvent]
    private void OnPoweredMapInit(Entity<KsContinuousSoundOnPoweredComponent> entity, ref MapInitEvent args)
    {
        _continuousSoundSystem.SetActive(entity, entity.Comp.Sound, _powerReceiverSystem.IsPowered(entity.Owner));
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsContinuousSoundOnPoweredComponent> entity, ref PowerChangedEvent args)
    {
        _continuousSoundSystem.SetActive(entity, entity.Comp.Sound, args.Powered);
    }
}
