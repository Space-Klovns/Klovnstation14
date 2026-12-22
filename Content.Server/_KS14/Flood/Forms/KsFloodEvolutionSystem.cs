using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server.Hands.Systems;
using Content.Server.Inventory;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Replaces bodies with new forms, and produces the forms that the hive has room for.
/// </summary>
public sealed partial class KsFloodEvolutionSystem : KsSharedFloodEvolutionSystem
{
    [Dependency] private HandsSystem _handsSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private ServerInventorySystem _inventorySystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedStorageSystem _storageSystem = default!;
    [Dependency] private SharedSubdermalImplantSystem _implantSystem = default!;
    [Dependency] private EntityQuery<KsFloodBasicFormComponent> _basicFormQuery = default!;

    protected override bool TryEvolve(EntityUid uid, KsFloodEvolveActionEvent args)
    {
        // No direct promotion of admin variants or repeat evolution to heal.
        if (args.NeedsBasicForm && !_basicFormQuery.HasComp(uid) ||
            _hiveSystem.GetState().Stage < args.MinimumStage ||
            args.NeedsLeadership && !_leadershipSystem.CanLead())
            return false;

        Replace(uid, args.Prototype);
        return true;
    }

    protected override bool TrySpawn(EntityUid originUid, KsFloodSpawnActionEvent args)
    {
        if (!_hiveSystem.CanSpawn(infectors: args.Infector))
            return false;

        SpawnAtPosition(args.Prototype, Transform(originUid).Coordinates);
        return true;
    }

    /// <summary>
    /// Swaps a body for a new form, which takes over its mind and implants. Everything it wore or held is dropped.
    /// </summary>
    /// <param name="fromCorpse">Whether the new form keeps the body's name, and a player's extra health.</param>
    /// <param name="revived">Whether this uses up the one time that a combat form can be reanimated.</param>
    public void Replace(EntityUid original, EntProtoId prototype, bool fromCorpse = false, bool revived = false)
    {
        var next = SpawnAtPosition(prototype, Transform(original).Coordinates);
        var nextForm = Comp<KsFloodFormComponent>(next);
        _formSystem.SetReanimated((next, nextForm), revived);
        if (fromCorpse)
            _metaDataSystem.SetEntityName(next, Name(original));

        if (_inventorySystem.TryGetContainerSlotEnumerator(original, out var slots))
        {
            while (slots.MoveNext(out var slot))
                _inventorySystem.TryUnequip(original, slot.ID, true, true);
        }

        foreach (var item in _handsSystem.EnumerateHeld(original))
            _handsSystem.TryDrop(original, item, checkActionBlocker: false);

        TransferImplants(original, next);

        if (_mindSystem.TryGetMind(original, out var mindId, out var mind))
        {
            // Only newly infected hosts with a mind get the source's health bonus.
            if (fromCorpse && !revived && _mobThresholdSystem.TryGetDeadThreshold(next, out var health))
                _mobThresholdSystem.SetMobStateThreshold(next, health.Value * nextForm.ConvertedHealthMultiplier, MobState.Dead);

            _mindSystem.TransferTo(mindId, next, mind: mind);
        }

        QueueDel(original);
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
