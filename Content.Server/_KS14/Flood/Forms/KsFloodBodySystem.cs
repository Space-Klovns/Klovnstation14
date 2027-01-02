using Content.Server._KS14.Alligators;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Hands.Systems;
using Content.Server.Inventory;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Atmos.Components;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Devour.Components;
using Content.Shared.Ensnaring;
using Content.Shared.Ghost;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NameModifier.EntitySystems;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Replaces bodies with new forms, and carries over what a caller asks for.
/// </summary>
public sealed partial class KsFloodBodySystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private FlammableSystem _flammableSystem = default!;
    [Dependency] private HandsSystem _handsSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private NameModifierSystem _nameModifierSystem = default!;
    [Dependency] private ServerInventorySystem _inventorySystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedEnsnareableSystem _ensnareableSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedStorageSystem _storageSystem = default!;
    [Dependency] private SharedSubdermalImplantSystem _implantSystem = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<FlammableComponent> _flammableQuery = default!;

    /// <summary>
    /// Swaps a body for a new form, which takes over its mind, implants and fire. Everything it wore, held, stored or had
    /// eaten is dropped, and so is what held it down.
    /// </summary>
    /// <param name="prepare">Sets up the new body before the mind moves in. The old one still exists.</param>
    /// <returns>The new form.</returns>
    public EntityUid Replace(EntityUid original, EntProtoId prototype, Action<Entity<KsFloodFormComponent>> prepare)
    {
        var next = SpawnAtPosition(prototype, Transform(original).Coordinates);
        var nextForm = Comp<KsFloodFormComponent>(next);

        if (_inventorySystem.TryGetContainerSlotEnumerator(original, out var slots))
        {
            while (slots.MoveNext(out var slot))
                _inventorySystem.TryUnequip(original, slot.ID, silent: true, force: true);
        }

        foreach (var item in _handsSystem.EnumerateHeld(original))
            _handsSystem.TryDrop(original, item, checkActionBlocker: false);

        DropContents(original);
        TransferImplants(original, next);
        CarryFire(original, next);
        prepare((next, nextForm));

        if (_mindSystem.TryGetMind(original, out var mindId, out var mind))
        {
            // A player who ghosted from the old body is only visiting the ghost, and is brought back into the new one.
            // An aghosted admin stays where they are.
            var isAdminGhost = TryComp<GhostComponent>(mind.VisitingEntity, out var ghostComponent) && ghostComponent.CanGhostInteract;
            _mindSystem.TransferTo(mindId, next, ghostCheckOverride: !isAdminGhost, mind: mind);
        }

        QueueDel(original);
        return next;
    }

    /// <summary>
    /// Gives the new body the name of the old one.
    /// </summary>
    public void CarryName(EntityUid original, EntityUid next)
    {
        // The base name, as the new body adds its own modifiers to it.
        _metaDataSystem.SetEntityName(next, _nameModifierSystem.GetBaseName(original));
    }

    /// <summary>
    /// Gives a body the extra health of a converted player. Do this before carrying wounds over to it.
    /// </summary>
    public void GiveHostBonus(Entity<KsFloodFormComponent> entity)
    {
        if (!_mobThresholdSystem.TryGetDeadThreshold(entity, out var health))
            return;

        _formSystem.SetHostBonus(entity, true);
        _mobThresholdSystem.SetMobStateThreshold(entity, health.Value * entity.Comp.ConvertedHealthMultiplier, MobState.Dead);
    }

    /// <summary>
    /// Wounds the new body by the same share of its health as the old one had lost.
    /// </summary>
    public void CarryWounds(EntityUid original, EntityUid next)
    {
        if (!_damageableQuery.TryComp(original, out var damageableComponent) ||
            !_mobThresholdSystem.TryGetDeadThreshold(original, out var previousHealth) ||
            !_mobThresholdSystem.TryGetDeadThreshold(next, out var health))
            return;

        var scale = (float)health.Value / (float)previousHealth.Value;
        _damageableSystem.SetDamage(next, _damageableSystem.GetPositiveDamage((original, damageableComponent)) * scale);
    }

    // A new body is no way to put out a fire.
    private void CarryFire(EntityUid original, EntityUid next)
    {
        if (!_flammableQuery.TryComp(original, out var previousFlammable) ||
            !_flammableQuery.TryComp(next, out var flammableComponent))
            return;

        _flammableSystem.SetFireStacks(next, previousFlammable.FireStacks, flammableComponent);
        if (previousFlammable.OnFire)
            _flammableSystem.Ignite(next, original, flammableComponent);
    }

    // What is inside a body besides its slots, hands and implants goes down with it, unless something takes it out.
    private void DropContents(EntityUid original)
    {
        if (TryComp<StorageComponent>(original, out var storageComponent))
            Drop(storageComponent.Container);

        if (TryComp<DevourerComponent>(original, out var devourerComponent))
            Drop(devourerComponent.Stomach);

        if (TryComp<CuffableComponent>(original, out var cuffableComponent))
            Drop(cuffableComponent.Container);

        if (_containerSystem.TryGetContainer(original, KsAlligatorSystem.StomachContainerId, out var stomach))
            Drop(stomach);

        _ensnareableSystem.ForceFreeAll(original);
    }

    // Forced, as nothing may keep an item in a body that is about to be gone.
    private void Drop(BaseContainer? container)
    {
        if (container != null)
            _containerSystem.EmptyContainer(container, force: true);
    }

    private void TransferImplants(EntityUid original, EntityUid next)
    {
        if (!TryComp<ImplantedComponent>(original, out var implanted))
            return;

        foreach (var implant in new List<EntityUid>(implanted.ImplantContainer.ContainedEntities))
        {
            if (TerminatingOrDeleted(implant) || EntityManager.IsQueuedForDeletion(implant))
                continue;

            // Removing a storage implant ejects its contents; keep their actual entities and layout.
            var contents = TryComp<StorageComponent>(implant, out var storage)
                ? new Dictionary<EntityUid, ItemStorageLocation>(storage.StoredItems)
                : null;

            // ForceImplant sets ImplantedEntity before insertion. Detach first so removal
            // callbacks (radio, actions, mindshield) still refer to the old body.
            if (!_containerSystem.Remove(implant, implanted.ImplantContainer, force: true))
                continue;

            if (TerminatingOrDeleted(implant) || EntityManager.IsQueuedForDeletion(implant))
                continue;

            _implantSystem.ForceImplant(next, implant);
            if (contents == null)
                continue;

            foreach (var (item, location) in contents)
            {
                if (!TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item))
                    _storageSystem.InsertAt(implant, item, location, out _, playSound: false, stackAutomatically: false);
            }
        }
    }
}
