using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server.Hands.Systems;
using Content.Server.Inventory;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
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
/// Replaces bodies with new forms, and produces the forms that the hive has room for.
/// </summary>
public sealed partial class KsFloodEvolutionSystem : KsSharedFloodEvolutionSystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private HandsSystem _handsSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] private NameModifierSystem _nameModifierSystem = default!;
    [Dependency] private ServerInventorySystem _inventorySystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedStorageSystem _storageSystem = default!;
    [Dependency] private SharedSubdermalImplantSystem _implantSystem = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    /// <inheritdoc/>
    protected override KsPopupMessage? GetEvolveRefusal(Entity<KsFloodFormComponent> entity, KsFloodEvolveActionEvent args)
    {
        if (base.GetEvolveRefusal(entity, args) is { } reason)
            return reason;

        if (_hiveSystem.GetState().Stage < args.MinimumStage)
            return KsPopupMessage.Create("ks-flood-refused-stage", ("stage", args.MinimumStage));

        return args.NeedsLeadership && !_leadershipSystem.CanLead() ? KsPopupMessage.Create("ks-flood-reserved") : null;
    }

    /// <inheritdoc/>
    protected override KsPopupMessage? GetSpawnRefusal(KsFloodSpawnActionEvent args)
        => _hiveSystem.CanSpawn(infectors: args.Infector) ? null : KsPopupMessage.Create("ks-flood-refused-full");

    /// <inheritdoc/>
    protected override void Evolve(EntityUid uid, KsFloodEvolveActionEvent args)
        => Replace(uid, args.Prototype);

    /// <inheritdoc/>
    protected override void Spawn(EntityUid originUid, KsFloodSpawnActionEvent args)
        => SpawnAtPosition(args.Prototype, Transform(originUid).Coordinates);

    /// <summary>
    /// Swaps a body for a new form, which takes over its mind and implants. Everything it wore or held is dropped.
    /// </summary>
    /// <param name="fromCorpse">
    /// Whether the body was dead. If not, it is evolving: it stays as wounded as it was and as spent as it was, and
    /// produces nothing until a full cooldown has passed.
    /// </param>
    /// <param name="revived">Whether this uses up the one time that a combat form can be reanimated.</param>
    /// <returns>The new form.</returns>
    public EntityUid Replace(EntityUid original, EntProtoId prototype, bool fromCorpse = false, bool revived = false)
    {
        var next = SpawnAtPosition(prototype, Transform(original).Coordinates);
        var nextForm = Comp<KsFloodFormComponent>(next);
        var previousForm = fromCorpse ? null : _formQuery.CompOrNull(original);
        _formSystem.SetReanimated((next, nextForm), revived || previousForm is { Reanimated: true });

        // An evolving body only hands on a name that it was given, not the one of the form it is leaving.
        // The base name, as the new body adds its own modifiers to it.
        var name = _nameModifierSystem.GetBaseName(original);
        if (fromCorpse || name != Prototype(original)?.Name)
            _metaDataSystem.SetEntityName(next, name);

        if (_inventorySystem.TryGetContainerSlotEnumerator(original, out var slots))
        {
            while (slots.MoveNext(out var slot))
                _inventorySystem.TryUnequip(original, slot.ID, true, true);
        }

        foreach (var item in _handsSystem.EnumerateHeld(original))
            _handsSystem.TryDrop(original, item, checkActionBlocker: false);

        TransferImplants(original, next);

        var hasMind = _mindSystem.TryGetMind(original, out var mindId, out var mind);

        // Only newly infected hosts with a mind get the source's health bonus.
        var hostBonus = fromCorpse ? !revived && hasMind : previousForm is { HostBonus: true };
        if (hostBonus && _mobThresholdSystem.TryGetDeadThreshold(next, out var health))
        {
            _formSystem.SetHostBonus((next, nextForm), true);
            _mobThresholdSystem.SetMobStateThreshold(next, health.Value * nextForm.ConvertedHealthMultiplier, MobState.Dead);
        }

        if (!fromCorpse)
        {
            CarryWounds(original, next);
            StartProductionCooldowns(next);
        }

        if (hasMind)
            _mindSystem.TransferTo(mindId, next, mind: mind);

        QueueDel(original);
        return next;
    }

    /// <summary>
    /// Wounds the new body by the same share of its health as the old one had lost.
    /// </summary>
    private void CarryWounds(EntityUid original, EntityUid next)
    {
        if (!_damageableQuery.TryComp(original, out var damageableComponent) ||
            !_mobThresholdSystem.TryGetDeadThreshold(original, out var previousHealth) ||
            !_mobThresholdSystem.TryGetDeadThreshold(next, out var health))
            return;

        var scale = (float)health.Value / (float)previousHealth.Value;
        _damageableSystem.SetDamage(next, _damageableSystem.GetPositiveDamage((original, damageableComponent)) * scale);
    }

    private void StartProductionCooldowns(EntityUid uid)
    {
        foreach (var action in _actionsSystem.GetActions(uid))
        {
            if (_actionsSystem.GetEvent(action.Owner) is KsFloodSpawnActionEvent)
                _actionsSystem.StartUseDelay((action, action));
        }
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
