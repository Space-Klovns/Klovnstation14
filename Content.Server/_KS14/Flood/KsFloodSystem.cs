using Content.Server.Hands.Systems;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Inventory;
using Content.Server.NPC.Systems;
using Content.Server.NPC;
using Content.Server.Speech.Components;
using Content.Shared.Body.Components;
using Content.Shared.Actions.Components;
using Content.Shared.Body;
using Content.Shared.Buckle.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Implants.Components;
using Content.Shared.Implants;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mech.Components;
using Content.Shared.Physics;
using Robust.Shared.Map.Components;
using Content.Shared.Mind.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs;
using Content.Shared.Pointing;
using Content.Shared.Roles;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem : SharedKsFloodSystem
{
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedRoleSystem _roles = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ServerInventorySystem _inventory = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SmokeSystem _smoke = default!;
    [Dependency] private NPCSystem _npc = default!;

    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Carrier = "KsFloodCarrier";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Role = "MindRoleKsFlood";
    private static readonly SoundSpecifier Bite = new SoundPathSpecifier("/Audio/_KS14/Flood/bite.ogg");
    private static readonly SoundSpecifier Burst = new SoundPathSpecifier("/Audio/_KS14/Flood/burst.ogg");
    private static readonly SoundSpecifier Join = new SoundPathSpecifier("/Audio/_KS14/Flood/join.ogg");
    private static readonly DamageSpecifier LatchDamage = new() { DamageDict = { ["Blunt"] = 10 } };

    private static readonly EntProtoId Smoke = "Smoke";
    private static readonly ProtoId<ReagentPrototype> Irritant = "Histamine";
    private TimeSpan _nextUpdate;

    [SubscribeLocalEvent(after: [typeof(HandsSystem)])]
    private void OnFormInit(EntityUid uid, KsFloodFormComponent form, MapInitEvent args)
    {
        Silence(uid, form);
        form.NextAutoSpread = _time.CurTime + TimeSpan.FromSeconds(_random.Next(10, 21));
        form.NextMerge = _time.CurTime + TimeSpan.FromSeconds(3);
        // Starting hands are created at MapInit. Never leave a loose gun
        // behind if another component prevented the starting loadout.
        if (form.Weapon is not { } weapon)
            return;

        var gun = SpawnAtPosition(weapon, Transform(uid).Coordinates);
        if (!_hands.TryPickupAnyHand(uid, gun, checkActionBlocker: false, animate: false))
            QueueDel(gun);
    }

    private void ReleaseSpores(EntityCoordinates position)
    {
        _audio.PlayPvs(Burst, position);
        _smoke.StartSmoke(SpawnAtPosition(Smoke, position), new Solution(Irritant, 3), 2f, 0);
    }

    [SubscribeLocalEvent]
    private void OnMindAdded(EntityUid uid, KsFloodFormComponent component, MindAddedMessage args)
    {
        var joining = !_roles.MindHasRole<KsFloodRoleComponent>(args.Mind);

        // GhostRoleSystem grants its roles after TransferTo. Check again after that call returns.
        var mindId = args.Mind.Owner;
        Robust.Shared.Timing.Timer.Spawn(0, () =>
        {
            if (!TerminatingOrDeleted(uid) && _mind.TryGetMind(uid, out var current, out var mind) &&
                current == mindId)
                JoinHive(current, mind);
        });
        if (joining)
            _audio.PlayEntity(Join, uid, uid);
    }

    [SubscribeLocalEvent]
    private void OnPoint(Entity<KsFloodFormComponent> ent, ref AfterPointedAtEvent args)
    {
        if (ent.Comp.Form == FloodForm.Overseer && State.IsAlive(ent.Owner) &&
            !Containers.IsEntityOrParentInContainer(ent.Owner) &&
            (ent.Comp.View is not { } view || !TerminatingOrDeleted(view) && OnCarpet(ent.Owner) && OnCarpet(view)) &&
            HasComp<HumanoidProfileComponent>(args.Pointed) && !State.IsDead(args.Pointed) &&
            _interaction.InRangeUnobstructed(ent.Comp.View ?? ent.Owner, args.Pointed, 15f))
            IssueOrder(ent.Comp.View ?? ent.Owner, Transform(args.Pointed).Coordinates, args.Pointed);
    }

    [SubscribeLocalEvent]
    private void OnHit(EntityUid uid, KsFloodFormComponent form, MeleeHitEvent args)
    {
        var ent = new Entity<KsFloodFormComponent>(uid, form);
        if (!args.IsHit || args.Handled || args.User != ent.Owner || args.HitEntities.Count == 0 ||
            !State.IsAlive(ent.Owner) || EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        if (ent.Comp.Form == FloodForm.Carrier)
        {
            args.Handled = true;
            Rupture(ent.Owner);
        }
        else if (ent.Comp.Form == FloodForm.Infector)
        {
            if (ent.Comp.Host != null)
            {
                args.Handled = true;
                return;
            }

            foreach (var target in args.HitEntities)
            {
                if (TryLatch(ent, target))
                {
                    args.Handled = true;
                    break;
                }
            }
        }
    }

    [SubscribeLocalEvent]
    private void OnDeath(EntityUid uid, KsFloodFormComponent form, MobStateChangedEvent args)
    {
        var ent = new Entity<KsFloodFormComponent>(uid, form);
        if (args.NewMobState != MobState.Dead || EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        if (ent.Comp.Form == FloodForm.Overseer)
        {
            EndView(uid, form);
            LoseOverseer();
        }
        else if (ent.Comp.Form == FloodForm.Carrier)
            Rupture(ent.Owner);
        else if (ent.Comp.Form == FloodForm.Infector)
        {
            Detach(ent);
            var position = Transform(uid).Coordinates;
            SpawnAtPosition(Remains, position);
            ReleaseSpores(position);
            QueueDel(uid);
        }
    }

    private void Rupture(EntityUid uid)
    {
        if (EntityManager.IsQueuedForDeletion(uid))
            return;

        var position = Transform(uid).Coordinates;
        ReleaseSpores(position);
        var count = _random.Next(6, 13);
        if (_mind.TryGetMind(uid, out var mindId, out var mind))
        {
            // Preserve the player even if no more AI are allowed.
            _mind.TransferTo(mindId, SpawnAtPosition(Infector, position), mind: mind);
            count--;
        }

        SpawnSwarm(uid, count, scatter: true);
        QueueDel(uid);
    }

    private int SpawnSwarm(EntityUid source, int count, bool scatter = false)
    {
        var total = Math.Min(count, RemainingCapacity(true));
        if (total == 0)
            return 0;

        var xform = Transform(source);
        var positions = new List<EntityCoordinates> { xform.Coordinates };
        if (scatter && xform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var map))
        {
            var origin = MapSystem.TileIndicesFor(grid, map, xform.Coordinates);
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
            {
                var indices = origin + new Vector2i(x, y);
                if (indices == origin || !MapSystem.TryGetTileRef(grid, map, indices, out var tile) ||
                    tile.Tile.IsEmpty || _turf.IsSpace(tile) || _turf.IsTileBlocked(tile, CollisionGroup.SmallMobMask))
                    continue;

                var center = MapSystem.GridTileToLocal(grid, map, indices);
                if (_interaction.InRangeUnobstructed(source, center, 3f, CollisionGroup.SmallMobMask))
                    positions.Add(center);
            }

            _random.Shuffle(positions);
        }

        for (var i = 0; i < total; i++)
            SpawnAtPosition(Infector, positions[i % positions.Count]);

        return total;
    }

    private bool CanSpawn(bool infectors) => RemainingCapacity(infectors) > 0;

    private int RemainingCapacity(bool infectors)
    {
        var remaining = PopulationCap;
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var form))
        {
            if ((form.Form == FloodForm.Infector) != infectors || !State.IsAlive(uid) ||
                EntityManager.IsQueuedForDeletion(uid) || !IsAutonomous(uid))
                continue;

            remaining -= form.Members;
            if (remaining <= 0)
                return 0;
        }

        return remaining;
    }

    // Automatic scans bypass the player action dispatcher, but must obey
    // the same life, containment, buckle and interaction restrictions.
    private bool CanActAsInfector(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           State.IsAlive(uid) && !Buckle.IsBuckled(uid) &&
           !Containers.IsEntityOrParentInContainer(uid) && _blocker.CanInteract(uid, null);

    private bool TryReanimate(EntityUid uid)
    {
        if (!CanActAsInfector(uid))
            return false;

        foreach (var corpse in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 2f))
        {
            if (!TryComp<KsFloodFormComponent>(corpse, out var form) || form.Form != FloodForm.Combat ||
                form.Reanimated || !State.IsDead(corpse) || EntityManager.IsQueuedForDeletion(corpse) ||
                HasComp<KsFloodHostComponent>(corpse) || Containers.IsEntityOrParentInContainer(corpse) ||
                !_interaction.InRangeUnobstructed(uid, corpse, 2f) || IsAutonomous(corpse) && !CanSpawn(false))
                continue;

            Replace(corpse, IsBaseCombat(corpse) ? new EntProtoId(MetaData(corpse).EntityPrototype!.ID) : Combat, true, true);
            QueueDel(uid);
            return true;
        }

        return false;
    }

    private bool Eligible(EntityUid target)
    {
        if (TerminatingOrDeleted(target) || EntityManager.IsQueuedForDeletion(target) || Containers.IsEntityOrParentInContainer(target) ||
            !HasComp<MobStateComponent>(target) || !HasComp<BodyComponent>(target) ||
            !HasComp<BloodstreamComponent>(target) || HasComp<SiliconLawBoundComponent>(target) ||
            HasComp<MechComponent>(target))
            return false;

        return !HasComp<KsFloodFormComponent>(target);
    }

    // Keep the planner and the actual latch scan in agreement about available corpses.
    internal bool CanSeekCorpse(EntityUid target)
        => Eligible(target) && State.IsDead(target) && !HasComp<StrapComponent>(target) && !HasComp<KsFloodHostComponent>(target);

    private bool TryLatch(Entity<KsFloodFormComponent> ent, EntityUid target)
    {
        if (_time.CurTime < ent.Comp.NextBite || !CanActAsInfector(ent.Owner) ||
            !Eligible(target) || HasComp<StrapComponent>(target) || HasComp<KsFloodHostComponent>(target) ||
            !_interaction.InRangeUnobstructed(ent.Owner, target, 1.5f))
            return false;

        var host = EnsureComp<KsFloodHostComponent>(target);
        host.Infector = ent.Owner;
        Dirty(target, host);
        EnsureComp<StrapComponent>(target);
        if (!Buckle.TryBuckle(ent.Owner, null, target, popup: false))
        {
            ClearHost(target, ent.Owner);
            return false;
        }

        ent.Comp.Host = target;
        StartLatchPhase(target, host, ent.Comp, State.IsDead(target));
        return true;
    }

    // Reset immediately, even when revival and death occur within one AI update.
    [SubscribeLocalEvent]
    private void OnHostState(EntityUid uid, KsFloodHostComponent host, MobStateChangedEvent args)
    {
        if (TryComp<KsFloodFormComponent>(host.Infector, out var form) && form.Host == uid && IsLatchedTo(host.Infector, uid))
            StartLatchPhase(uid, host, form, args.NewMobState == MobState.Dead);
    }

    private void StartLatchPhase(EntityUid target, KsFloodHostComponent host, KsFloodFormComponent form, bool dead)
    {
        if (!dead && host.ResistAction == null)
        {
            host.ResistAction = _actions.AddAction(target, Resist);
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-latched"), target, target);
        }

        form.NextBite = _time.CurTime + TimeSpan.FromSeconds(2);
        form.ConvertAt = dead ? _time.CurTime + TimeSpan.FromSeconds(12) : null;
    }

    [SubscribeLocalEvent]
    private void OnUnbuckled(Entity<KsFloodFormComponent> ent, ref UnbuckledEvent args)
    {
        if (ent.Comp.Host != args.Strap.Owner)
            return;

        ent.Comp.Host = null;
        ent.Comp.ConvertAt = null;
        ent.Comp.NextBite = _time.CurTime + TimeSpan.FromSeconds(3);
        ClearHost(args.Strap.Owner, ent.Owner);
    }

    private void RemoveResistAction(EntityUid target, KsFloodHostComponent host)
    {
        if (host.ResistAction is not { } action)
            return;

        host.ResistAction = null;
        if (TryComp<ActionComponent>(action, out var comp) && comp.AttachedEntity == target)
            _actions.RemoveAction(target, action);
    }

    private void ClearHost(EntityUid target, EntityUid infector)
    {
        if (TerminatingOrDeleted(target) || !TryComp<KsFloodHostComponent>(target, out var host) ||
            host.Infector != infector || host.LifeStage >= ComponentLifeStage.Stopping)
            return;

        RemoveResistAction(target, host);
        RemCompDeferred<KsFloodHostComponent>(target);
        RemCompDeferred<StrapComponent>(target);
    }

    // Admin removal of the host component must also remove the temporary
    // strap and action. Termination is already handled by SharedBuckleSystem.
    [SubscribeLocalEvent]
    private void OnHostShutdown(Entity<KsFloodHostComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent.Owner))
            return;

        RemoveResistAction(ent.Owner, ent.Comp);
        if (TryComp<KsFloodFormComponent>(ent.Comp.Infector, out var form) && form.Host == ent.Owner)
            Detach((ent.Comp.Infector, form));

        if (TryComp<StrapComponent>(ent.Owner, out var strap) && strap.LifeStage < ComponentLifeStage.Stopping)
            RemCompDeferred<StrapComponent>(ent.Owner);
    }

    private bool IsLatchedTo(EntityUid infector, EntityUid host)
        => TryComp<BuckleComponent>(infector, out var buckle) && buckle.BuckledTo == host;

    private void Detach(Entity<KsFloodFormComponent> ent)
    {
        if (ent.Comp.Host is not { } host)
            return;

        if (IsLatchedTo(ent.Owner, host))
            Buckle.Unbuckle(ent.Owner, null);
        if (ent.Comp.Host != null)
            ClearHost(host, ent.Owner);
        ent.Comp.Host = null;
        ent.Comp.ConvertAt = null;
    }

    private void UpdateInfector(Entity<KsFloodFormComponent> ent, TimeSpan now)
    {
        TrimSwarm(ent.Owner, ent.Comp);
        if (ent.Comp.Host is not { } host)
        {
            if (now < ent.Comp.NextBite || !CanActAsInfector(ent.Owner))
                return;

            // Controlled infectors choose their own victim or use Reanimate.
            if (!IsAutonomous(ent.Owner) || TryReanimate(ent.Owner))
                return;

            // Pursue the hive assignment before trying any other nearby corpse.
            if (_npc.TryGetNpc(ent.Owner, out var npc) &&
                npc.Blackboard.TryGetValue<EntityUid>(CorpseClaimKey, out var assigned, EntityManager) &&
                CanSeekCorpseFor(ent.Owner, assigned))
            {
                TryLatch(ent, assigned);
                return;
            }

            // Hostile HTN targets living mobs. Seek unclaimed corpses separately.
            foreach (var corpse in _lookup.GetEntitiesInRange(Transform(ent.Owner).Coordinates, 1.4f))
            {
                if (CanSeekCorpseFor(ent.Owner, corpse) && TryLatch(ent, corpse))
                    return;
            }

            TryMerge(ent.Owner, ent.Comp, now);
            return;
        }

        if (TerminatingOrDeleted(host) || !Eligible(host) || !IsLatchedTo(ent.Owner, host) ||
            !TryComp<KsFloodHostComponent>(host, out var attached) || attached.Infector != ent.Owner)
        {
            Detach(ent);
            return;
        }

        var dead = State.IsDead(host);
        if (dead)
            _jitter.DoJitter(host, TimeSpan.FromSeconds(0.6), true, 4f, 6f);

        if (now >= ent.Comp.NextBite)
        {
            ent.Comp.NextBite = now + TimeSpan.FromSeconds(2);
            _audio.PlayPvs(Bite, host);
            if (!dead)
                _damage.TryChangeDamage(host, LatchDamage, origin: ent.Owner);
        }

        if (!dead || ent.Comp.ConvertAt is not { } finish || now < finish)
            return;

        var humanoid = HasComp<HumanoidProfileComponent>(host) || HasComp<MonkeyAccentComponent>(host);
        if (!_mind.TryGetMind(host, out _, out _) && !CanSpawn(false))
            return;

        Detach(ent);
        Replace(host, humanoid ? CombatForHost(host) : Carrier, true);
        _infectedHosts++;
        QueueDel(ent.Owner);
    }

    private static readonly Dictionary<string, EntProtoId> HostCombatForms = new()
    {
        ["Reptilian"] = "KsFloodCombatReptilian",
        ["Dwarf"] = "KsFloodCombatDwarf",
        ["Moth"] = "KsFloodCombatMoth",
        ["Arachnid"] = "KsFloodCombatArachnid",
        ["Diona"] = "KsFloodCombatDiona",
        ["SlimePerson"] = "KsFloodCombatSlimePerson",
        ["Vulpkanin"] = "KsFloodCombatVulpkanin",
        ["Vox"] = "KsFloodCombatVox",
        ["Skeleton"] = "KsFloodCombatSkeleton",
        ["Gingerbread"] = "KsFloodCombatGingerbread",
        ["Monkey"] = "KsFloodCombatMonkey",
    };

    private EntProtoId CombatForHost(EntityUid host)
    {
        if (TryComp<HumanoidProfileComponent>(host, out var humanoid) &&
            HostCombatForms.TryGetValue(humanoid.Species.Id, out var variant))
            return variant;

        return HasComp<MonkeyAccentComponent>(host) ? HostCombatForms["Monkey"] : Combat;
    }

    private bool IsBaseCombat(EntityUid uid)
    {
        var id = MetaData(uid).EntityPrototype?.ID;
        if (id == Combat.Id)
            return true;
        foreach (var form in HostCombatForms.Values)
        {
            if (form.Id == id)
                return true;
        }

        return false;
    }

    private void Replace(EntityUid original, EntProtoId prototype, bool fromCorpse = false, bool revived = false)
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
