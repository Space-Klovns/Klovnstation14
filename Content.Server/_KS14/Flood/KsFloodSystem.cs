using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Inventory;
using Content.Server.NPC.Systems;
using Content.Server.NPC;
using Content.Server.Speech.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body;
using Content.Shared.Buckle.Components;
using Content.Shared.Buckle;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Implants.Components;
using Content.Shared.Implants;
using Content.Shared.Interaction;
using Content.Shared.Mech.Components;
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
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem : EntitySystem
{
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private MobStateSystem _state = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedRoleSystem _roles = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ServerInventorySystem _inventory = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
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

    [SubscribeLocalEvent]
    private void OnFormInit(EntityUid uid, KsFloodFormComponent form, MapInitEvent args)
    {
        Silence(uid, form);
        form.NextMerge = _time.CurTime + TimeSpan.FromSeconds(3);
        form.NextSpawn = _time.CurTime + TimeSpan.FromSeconds(form.Form == FloodForm.Constructor ? 45 : 30);
        if (form.Weapon is { } weapon)
            _hands.TryPickupAnyHand(uid, Spawn(weapon, Transform(uid).Coordinates), checkActionBlocker: false);
    }

    private void ReleaseSpores(EntityCoordinates position)
    {
        _audio.PlayPvs(Burst, position);
        _smoke.StartSmoke(Spawn(Smoke, position), new Solution(Irritant, 3), 2f, 0);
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
        if (ent.Comp.Form != FloodForm.Overseer || !HasComp<HumanoidProfileComponent>(args.Pointed) ||
            !_interaction.InRangeUnobstructed(ent.Owner, args.Pointed, 12f))
            return;

        foreach (var ally in _lookup.GetEntitiesInRange(Transform(ent.Owner).Coordinates, 12f))
        {
            if (HasComp<KsFloodFormComponent>(ally) && _state.IsAlive(ally) && !_mind.TryGetMind(ally, out _, out _))
                _npc.SetBlackboard(ally, NPCBlackboard.CurrentOrderedTarget, args.Pointed);
        }
    }

    [SubscribeLocalEvent]
    private void OnHit(EntityUid uid, KsFloodFormComponent form, MeleeHitEvent args)
    {
        var ent = new Entity<KsFloodFormComponent>(uid, form);
        if (!args.IsHit || args.Handled || args.User != ent.Owner || args.HitEntities.Count == 0 ||
            !_state.IsAlive(ent.Owner) || EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        if (ent.Comp.Form == FloodForm.Carrier)
            Rupture(ent.Owner);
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
            LoseOverseer();
        else if (ent.Comp.Form == FloodForm.Carrier)
            Rupture(ent.Owner);
        else if (ent.Comp.Form == FloodForm.Infector)
        {
            Detach(ent);
            UpdateSwarmLayers(uid, 0);
            ReleaseSpores(Transform(ent.Owner).Coordinates);
        }
    }

    private void Rupture(EntityUid uid)
    {
        var position = Transform(uid).Coordinates;
        ReleaseSpores(position);
        var count = _random.Next(6, 13);
        if (_mind.TryGetMind(uid, out var mindId, out var mind))
        {
            _mind.TransferTo(mindId, Spawn(Infector, position), mind: mind);
            count--;
        }

        SpawnSwarm(position, count);
        QueueDel(uid);
    }

    private void SpawnSwarm(EntityCoordinates position, int count)
    {
        for (var i = 0; i < count && CanSpawn(true); i++)
            Spawn(Infector, position);
    }

    private bool CanSpawn(bool infectors)
    {
        var count = 0;
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var form))
        {
            if ((form.Form == FloodForm.Infector) == infectors && _state.IsAlive(uid) &&
                !EntityManager.IsQueuedForDeletion(uid) && !_mind.TryGetMind(uid, out _, out _))
            {
                count += form.Members;
                if (count >= 30)
                    return false;
            }
        }

        return true;
    }

    private bool Eligible(EntityUid target)
    {
        if (EntityManager.IsQueuedForDeletion(target) || _containers.IsEntityInContainer(target) ||
            !HasComp<MobStateComponent>(target) || !HasComp<BodyComponent>(target) ||
            !HasComp<BloodstreamComponent>(target) || HasComp<SiliconLawBoundComponent>(target) ||
            HasComp<MechComponent>(target))
            return false;

        return !TryComp<KsFloodFormComponent>(target, out var other) ||
               other.Form == FloodForm.Combat && !other.Reanimated && _state.IsDead(target);
    }

    private bool TryLatch(Entity<KsFloodFormComponent> ent, EntityUid target)
    {
        if (_time.CurTime < ent.Comp.NextBite || !Eligible(target) || HasComp<StrapComponent>(target) ||
            _buckle.IsBuckled(ent.Owner) || !_interaction.InRangeUnobstructed(ent.Owner, target, 1.5f))
            return false;

        var host = EnsureComp<KsFloodHostComponent>(target);
        host.Infector = ent.Owner;
        EnsureComp<StrapComponent>(target);
        if (!_buckle.TryBuckle(ent.Owner, null, target, popup: false))
        {
            ClearHost(target);
            return false;
        }

        ent.Comp.Host = target;
        if (_state.IsAlive(target))
        {
            host.ResistAction = _actions.AddAction(target, Resist);
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-latched"), target, target);
        }
        ent.Comp.NextBite = _time.CurTime + TimeSpan.FromSeconds(2);
        ent.Comp.ConvertAt = _state.IsDead(target) ? _time.CurTime + TimeSpan.FromSeconds(12) : null;
        return true;
    }

    [SubscribeLocalEvent]
    private void OnStrap(Entity<KsFloodHostComponent> host, ref StrapAttemptEvent args)
    {
        if (args.Buckle.Owner != host.Comp.Infector)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnUnbuckled(Entity<KsFloodFormComponent> ent, ref UnbuckledEvent args)
    {
        if (ent.Comp.Host != args.Strap.Owner)
            return;

        ent.Comp.Host = null;
        ent.Comp.ConvertAt = null;
        ent.Comp.NextBite = _time.CurTime + TimeSpan.FromSeconds(3);
        ClearHost(args.Strap.Owner);
    }

    private void ClearHost(EntityUid target)
    {
        if (TerminatingOrDeleted(target) || !TryComp<KsFloodHostComponent>(target, out var host))
            return;

        if (host.ResistAction is { } action)
        {
            host.ResistAction = null;
            _actions.RemoveAction(target, action);
        }

        RemCompDeferred<KsFloodHostComponent>(target);
        RemCompDeferred<StrapComponent>(target);
    }

    private void Detach(Entity<KsFloodFormComponent> ent)
    {
        if (ent.Comp.Host is not { } host)
            return;

        _buckle.Unbuckle(ent.Owner, null);
        if (ent.Comp.Host != null)
            ClearHost(host);
        ent.Comp.Host = null;
        ent.Comp.ConvertAt = null;
    }

    private void UpdateInfector(Entity<KsFloodFormComponent> ent, TimeSpan now)
    {
        TrimSwarm(ent.Owner, ent.Comp);
        if (ent.Comp.Host is not { } host)
        {
            if (now < ent.Comp.NextBite || _containers.IsEntityInContainer(ent.Owner))
                return;

            // Hostile HTN targets living mobs. Seek corpses separately.
            foreach (var corpse in _lookup.GetEntitiesInRange(Transform(ent.Owner).Coordinates, 1.4f))
            {
                if (HasComp<MobStateComponent>(corpse) && _state.IsDead(corpse) && TryLatch(ent, corpse))
                    return;
            }

            TryMerge(ent.Owner, ent.Comp, now);
            return;
        }

        if (TerminatingOrDeleted(host) || !Eligible(host) || !_buckle.IsBuckled(ent.Owner) ||
            !TryComp<KsFloodHostComponent>(host, out var attached) || attached.Infector != ent.Owner)
        {
            Detach(ent);
            return;
        }

        var dead = _state.IsDead(host);
        if (!dead)
            ent.Comp.ConvertAt = null;
        else
            ent.Comp.ConvertAt ??= now + TimeSpan.FromSeconds(12);

        if (now >= ent.Comp.NextBite)
        {
            ent.Comp.NextBite = now + TimeSpan.FromSeconds(2);
            _audio.PlayPvs(Bite, host);
            if (!dead)
                _damage.TryChangeDamage(host, LatchDamage, origin: ent.Owner);
        }

        if (!dead || ent.Comp.ConvertAt is not { } finish || now < finish)
            return;

        var revive = HasComp<KsFloodFormComponent>(host);
        var humanoid = HasComp<HumanoidProfileComponent>(host) || HasComp<MonkeyAccentComponent>(host);
        if (!_mind.TryGetMind(host, out _, out _) && !CanSpawn(false))
            return;

        Detach(ent);
        Replace(host, revive || humanoid ? Combat : Carrier, true, revive);
        if (!revive)
            _infectedHosts++;
        QueueDel(ent.Owner);
    }

    private void Replace(EntityUid original, EntProtoId prototype, bool fromCorpse = false, bool revived = false)
    {
        var next = Spawn(prototype, Transform(original).Coordinates);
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

        // Move the actual implants, including stored contents and remaining charges.
        if (TryComp<ImplantedComponent>(original, out var implanted))
        {
            foreach (var implant in new List<EntityUid>(implanted.ImplantContainer.ContainedEntities))
                _implants.ForceImplant(next, implant);
        }

        if (_mind.TryGetMind(original, out var mindId, out var mind))
        {
            // Only newly infected hosts with a mind get the source's health bonus.
            if (fromCorpse && !revived && _thresholds.TryGetDeadThreshold(next, out var health))
                _thresholds.SetMobStateThreshold(next, health.Value * 1.5f, MobState.Dead);

            _mind.TransferTo(mindId, next, mind: mind);
        }

        QueueDel(original);
    }
}
