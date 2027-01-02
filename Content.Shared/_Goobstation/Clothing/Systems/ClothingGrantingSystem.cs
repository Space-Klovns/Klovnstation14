using Content.Shared._Goobstation.Clothing.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory.Events;
using Content.Shared.Tag;
using Robust.Shared.Network; // KS14
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;

namespace Content.Shared._Goobstation.Clothing.Systems;

public sealed partial class ClothingGrantingSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IComponentFactory _componentFactory = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private INetManager _netManager = default!; // KS14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ClothingGrantComponentComponent, GotEquippedEvent>(OnCompEquip);
        SubscribeLocalEvent<ClothingGrantComponentComponent, GotUnequippedEvent>(OnCompUnequip);

        SubscribeLocalEvent<ClothingGrantTagComponent, GotEquippedEvent>(OnTagEquip);
        SubscribeLocalEvent<ClothingGrantTagComponent, GotUnequippedEvent>(OnTagUnequip);
    }

    private void OnCompEquip(EntityUid uid, ClothingGrantComponentComponent component, GotEquippedEvent args)
    {
        if (!TryComp<ClothingComponent>(uid, out var clothing)) return;

        if (!clothing.Slots.HasFlag(args.SlotFlags)) return;

        // Goobstation
        //if (component.Components.Count > 1)
        //{
        //    Logger.Error("Although a component registry supports multiple components, we cannot bookkeep more than 1 component for ClothingGrantComponent at this time.");
        //    return;
        //}

        // KS14: Made this less abhorrent WTF is wrong with goobcoders?
        if (_gameTiming.ApplyingState)
            return;

        // KS14 start: record what this garment grants, so that unequipping leaves the wearer's own components alone.
        //      Only the first prediction of an equip sees the wearer as they were before it.
        if (_gameTiming.IsFirstTimePredicted)
        {
            foreach (var (name, _) in component.Components)
                component.Active[name] = !HasComp(args.EquipTarget, _componentFactory.GetRegistration(name).Type);
        }
        // KS14 end

        EntityManager.AddComponents(args.EquipTarget, component.Components, removeExisting: false);
    }

    private void OnCompUnequip(EntityUid uid, ClothingGrantComponentComponent component, GotUnequippedEvent args)
    {
        // Goobstation
        //if (!component.IsActive) return;

        // KS14: Made this less abhorrent WTF is wrong with goobcoders?
        if (_gameTiming.ApplyingState)
            return;

        // KS14 start: worn in a slot it isn't for, such as a pocket, it granted nothing, and its record is of an earlier wearer.
        if (!TryComp<ClothingComponent>(uid, out var clothing) || !clothing.Slots.HasFlag(args.SlotFlags))
            return;

        // Remove only what was granted. With no record (worn since before this client or this save
        //      saw it) the client leaves removal to the server, and the server removes everything listed.
        foreach (var (name, _) in component.Components)
        {
            if (component.Active.TryGetValue(name, out var granted) ? granted : _netManager.IsServer)
                RemComp(args.EquipTarget, _componentFactory.GetRegistration(name).Type);
        }
        // KS14 end

        // Goobstation
        //component.IsActive = false;
    }

    private void OnTagEquip(EntityUid uid, ClothingGrantTagComponent component, GotEquippedEvent args)
    {
        if (!TryComp<ClothingComponent>(uid, out var clothing))
            return;

        if (!clothing.Slots.HasFlag(args.SlotFlags))
            return;

        EnsureComp<TagComponent>(args.EquipTarget);
        _tagSystem.AddTag(args.EquipTarget, component.Tag);

        component.IsActive = true;
    }

    private void OnTagUnequip(EntityUid uid, ClothingGrantTagComponent component, GotUnequippedEvent args)
    {
        if (!component.IsActive)
            return;

        _tagSystem.RemoveTag(args.EquipTarget, component.Tag);

        component.IsActive = false;
    }
}
