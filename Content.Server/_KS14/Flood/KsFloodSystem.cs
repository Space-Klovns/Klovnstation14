using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.Flood.Npc;
using Content.Server.Hands.Systems;
using Content.Server.Inventory;
using Content.Server.NPC.Systems;
using Content.Server._KS14.NPC.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Implants.Components;
using Content.Shared.Implants;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs;
using Content.Shared.Pointing;
using Content.Shared.Standing;
using Content.Shared.Popups;
using Content.Shared._KS14.Flood;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem : SharedKsFloodSystem
{
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ServerInventorySystem _inventory = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private KsFloodGrowthSystem _growthSystem = default!;
    [Dependency] private NPCSystem _npc = default!;
    [Dependency] private NpcSensorSystem _sensors = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan HealInterval = TimeSpan.FromSeconds(5);

    private static readonly EntProtoId Carrier = "KsFloodCarrier";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Infector = "KsFloodInfector";

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;
        UpdateScouts(now);

        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var form))
        {
            if (!EntityManager.IsQueuedForDeletion(uid) && State.IsAlive(uid))
                UpdateForm(uid, form, now);
        }
    }

    private void UpdateForm(EntityUid uid, KsFloodFormComponent form, TimeSpan now)
    {
        if (form.View is { } view && (TerminatingOrDeleted(view) || !CarpetSystem.IsOnCarpet(view) ||
            !CarpetSystem.IsOnCarpet(uid) || Containers.IsEntityOrParentInContainer(uid)))
            EndView(uid, form);

        if (now < form.NextBuild || Containers.IsEntityOrParentInContainer(uid))
            return;

        form.NextBuild = now + HealInterval;
        if (!Buckle.IsBuckled(uid) && !_standing.IsDown(uid) && CarpetSystem.IsOnCarpet(uid))
            _damage.HealEvenly(uid, -2.5f);
    }

    [SubscribeLocalEvent(after: [typeof(HandsSystem)])]
    private void OnFormInit(EntityUid uid, KsFloodFormComponent form, MapInitEvent args)
    {
        _leadershipSystem.SilenceIfRecovering((uid, form));
        // Starting hands are created at MapInit. Never leave a loose gun
        // behind if another component prevented the starting loadout.
        if (form.Weapon is not { } weapon)
            return;

        var gun = SpawnAtPosition(weapon, Transform(uid).Coordinates);
        if (!_hands.TryPickupAnyHand(uid, gun, checkActionBlocker: false, animate: false))
            QueueDel(gun);
    }

    [SubscribeLocalEvent]
    private void OnPoint(Entity<KsFloodFormComponent> ent, ref AfterPointedAtEvent args)
    {
        if (ent.Comp.Form == FloodForm.Overseer && CanUseAbilities(ent.Owner) &&
            TryGetAbilityOrigin(ent.AsNullable(), out var origin) &&
            HasComp<HumanoidProfileComponent>(args.Pointed) && !State.IsDead(args.Pointed) &&
            _interaction.InRangeUnobstructed(origin, args.Pointed, 15f))
            IssueOrder(origin, Transform(args.Pointed).Coordinates, args.Pointed);
    }

    [SubscribeLocalEvent]
    private void OnDeath(EntityUid uid, KsFloodFormComponent form, MobStateChangedEvent args)
    {
        if (form.Form != FloodForm.Overseer || args.NewMobState != MobState.Dead ||
            EntityManager.IsQueuedForDeletion(uid))
            return;

        EndView(uid, form);
        _leadershipSystem.LoseOverseer();
    }

    protected override bool TryChangeHive(EntityUid uid, FloodAbility ability)
    {
        switch (ability)
        {
            case FloodAbility.View:
                return ToggleView(uid);
            case FloodAbility.Stalker:
            case FloodAbility.Vanguard:
                // No direct promotion of admin variants or repeat evolution to heal.
                if (!HasComp<KsFloodBasicFormComponent>(uid) || _hiveSystem.GetState().Stage < (ability == FloodAbility.Stalker ? 1 : 2) ||
                    !CarpetSystem.IsOnCarpet(uid))
                    return false;
                Replace(uid, ability == FloodAbility.Stalker ? "KsFloodStalker" : "KsFloodVanguard");
                return true;
            case FloodAbility.Constructor:
                Replace(uid, Constructor);
                return true;
            case FloodAbility.Carrier:
                Replace(uid, Carrier);
                return true;
            case FloodAbility.Overseer when _leadershipSystem.CanLead():
                Replace(uid, Overseer);
                return true;
            case FloodAbility.Infectors when _hiveSystem.CanSpawn(infectors: true):
                SpawnAtPosition(Infector, Transform(Comp<KsFloodFormComponent>(uid).View ?? uid).Coordinates);
                return true;
            case FloodAbility.Builders when _hiveSystem.CanSpawn(infectors: false):
                SpawnAtPosition(Constructor, Transform(Comp<KsFloodFormComponent>(uid).View ?? uid).Coordinates);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether no player controls this body, nor owns it while disconnected.
    /// </summary>
    public bool IsAutonomous(EntityUid uid)
        => !HasComp<ActorComponent>(uid) && !_mind.TryGetMind(uid, out _, out _);

    /// <summary>
    /// Swaps a body for a new form, which takes over its mind and implants. Everything it wore or held is dropped.
    /// </summary>
    /// <param name="fromCorpse">Whether the new form keeps the body's name, and a player's extra health.</param>
    /// <param name="revived">Whether this uses up the one time that a combat form can be reanimated.</param>
    public void Replace(EntityUid original, EntProtoId prototype, bool fromCorpse = false, bool revived = false)
    {
        var next = SpawnAtPosition(prototype, Transform(original).Coordinates);
        Comp<KsFloodFormComponent>(next).Reanimated = revived;
        if (fromCorpse)
            _metadata.SetEntityName(next, Name(original));

        if (_inventory.TryGetContainerSlotEnumerator(original, out var slots))
        {
            while (slots.MoveNext(out var slot))
                _inventory.TryUnequip(original, slot.ID, true, true);
        }

        foreach (var item in _hands.EnumerateHeld(original))
            _hands.TryDrop(original, item, checkActionBlocker: false);

        TransferImplants(original, next);

        if (_mind.TryGetMind(original, out var mindId, out var mind))
        {
            // Only newly infected hosts with a mind get the source's health bonus.
            if (fromCorpse && !revived && _thresholds.TryGetDeadThreshold(next, out var health))
                _thresholds.SetMobStateThreshold(next, health.Value * 1.5f, MobState.Dead);

            _mind.TransferTo(mindId, next, mind: mind);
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
            if (!Containers.Remove(implant, implanted.ImplantContainer, force: true))
                continue;

            if (TerminatingOrDeleted(implant) || EntityManager.IsQueuedForDeletion(implant))
                continue;

            _implants.ForceImplant(next, implant);
            if (contents == null)
                continue;

            foreach (var (item, location) in contents)
            {
                if (!TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item))
                    _storage.InsertAt(implant, item, location, out _, playSound: false, stackAutomatically: false);
            }
        }
    }
}
