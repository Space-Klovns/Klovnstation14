using Content.Server.Atmos.Components;
using Content.Server.Hands.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos;
using Content.Shared.Examine;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Standing;
using Content.Shared.Jittering;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    private void RunHiveActions(EntityUid uid, KsFloodFormComponent form)
    {
        var canAct = _blocker.CanInteract(uid, null);
        foreach (var action in _actions.GetActions(uid))
        {
            if (!_actions.ValidAction(action) ||
                _actions.GetEvent(action.Owner) is not KsFloodActionEvent ev ||
                ev.Ability is not (FloodAbility.Floor or FloodAbility.Infectors or FloodAbility.Rupture or FloodAbility.Builders))
                continue;

            if (ev.Ability == FloodAbility.Builders && !NeedsBuilder(uid))
                continue;
            if (ev.Ability == FloodAbility.Floor && _time.CurTime < form.NextAutoSpread)
                continue;

            // A fresh AI waits one production cycle. Ghosts taking over the
            // same body inherit the remaining delay on the granted action.
            if (ev.Ability == FloodAbility.Infectors && !form.ProductionStarted)
                _actions.StartUseDelay((action, action));
            else if (canAct)
            {
                if (ev.Ability == FloodAbility.Floor)
                {
                    form.NextAutoSpread = _time.CurTime + TimeSpan.FromSeconds(20);
                    if (HasEnoughCarpet(uid, 10))
                        continue;

                    if (OnCarpet(uid))
                    {
                        SpreadAround(uid, form.Form == FloodForm.Overseer ? 3 : 1);
                        continue;
                    }
                }

                _actions.PerformAction(uid, action, ev, predicted: false);
            }
        }
    }

    private bool NeedsBuilder(EntityUid uid)
    {
        var count = 0;
        foreach (var other in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 5f))
        {
            if (TryComp<KsFloodFormComponent>(other, out var ally) && ally.Form == FloodForm.Constructor &&
                State.IsAlive(other) && ++count >= 2)
                return false;
        }

        return true;
    }

    private bool HasEnoughCarpet(EntityUid uid, int limit)
    {
        var count = 0;
        foreach (var other in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 4f))
        {
            if (TryComp<KsBiomassComponent>(other, out var tile) && tile.Floor && ++count >= limit)
                return true;
        }

        return false;
    }

    private void SpreadAround(EntityUid uid, int remaining)
    {
        var start = _random.Next(Neighbours.Length);
        for (var i = 0; i < Neighbours.Length; i++)
        {
            if (Build(uid, Floor, Neighbours[(start + i) % Neighbours.Length]) && --remaining == 0)
                return;
        }
    }

    private bool ShouldRupture(EntityUid uid)
    {
        return IsAutonomous(uid) && _npc.TryGetNpc(uid, out var npc) &&
               npc.Blackboard.TryGetValue<EntityUid>("Target", out var target, EntityManager) &&
               !TerminatingOrDeleted(target) && !HasComp<KsFloodFormComponent>(target) &&
               State.IsAlive(target) && _interaction.InRangeUnobstructed(uid, target, 3f);
    }

    [SubscribeLocalEvent]
    private void OnSporeStep(Entity<KsBiomassComponent> ent, ref StepTriggeredOnEvent args)
    {
        if (!ent.Comp.Spores || ent.Comp.BurstAt != null)
            return;

        ent.Comp.BurstAt = _time.CurTime + TimeSpan.FromSeconds(2);
        _popup.PopupEntity(KsPopupMessage.Create("ks-flood-spores-swelling"), ent.Owner);
    }

    // Airtight is server-only. Keep that additional veto for mapped obstructions.
    protected override bool BlocksGrowth(EntityUid item)
        => HasComp<AirtightComponent>(item) || base.BlocksGrowth(item);

    protected override bool TryChangeHive(EntityUid uid, FloodAbility ability)
    {
        switch (ability)
        {
            case FloodAbility.View:
                return ToggleView(uid);
            case FloodAbility.Reanimate:
                return TryReanimate(uid);
            case FloodAbility.Stalker:
            case FloodAbility.Vanguard:
                // No direct promotion of admin variants or repeat evolution to heal.
                if (!IsBaseCombat(uid) || _infestationStage < (ability == FloodAbility.Stalker ? 1 : 2) ||
                    !OnCarpet(uid))
                    return false;
                Replace(uid, ability == FloodAbility.Stalker ? "KsFloodStalker" : "KsFloodVanguard");
                return true;
            case FloodAbility.Constructor:
                Replace(uid, Constructor);
                return true;
            case FloodAbility.Carrier:
                Replace(uid, Carrier);
                return true;
            case FloodAbility.Overseer when CanLead():
                Replace(uid, Overseer);
                return true;
            case FloodAbility.Rupture:
                Rupture(uid);
                return true;
            case FloodAbility.Infectors when CanSpawn(true):
                SpawnAtPosition(Infector, Transform(Comp<KsFloodFormComponent>(uid).View ?? uid).Coordinates);
                return true;
            case FloodAbility.Builders when CanSpawn(false):
                SpawnAtPosition(Constructor, Transform(Comp<KsFloodFormComponent>(uid).View ?? uid).Coordinates);
                return true;
            default:
                return false;
        }
    }

    [SubscribeLocalEvent(after: [typeof(HandsSystem)])]
    private void OnBiomassInit(Entity<KsBiomassComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextSpread = _time.CurTime + TimeSpan.FromSeconds(ent.Comp.Floor ? _random.Next(5, 11) : 30);
    }

    private static readonly TimeSpan CarrierDelay = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan WarningDelay = TimeSpan.FromSeconds(10);

    [SubscribeLocalEvent(after: [typeof(HandsSystem)])]
    private void OnGrowthInit(Entity<KsFloodGrowthComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextSpawn = _time.CurTime + CarrierDelay;
        ent.Comp.NextGas = _time.CurTime + TimeSpan.FromSeconds(10);
        Dirty(ent);
    }

    [SubscribeLocalEvent]
    private void OnGrowthExamined(EntityUid uid, KsFloodGrowthComponent growth, ExaminedEvent args)
    {
        if (!CanSeeGrowthTimer(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodGrowthComponent), KsExaminePriority.State))
        {
            args.PushMarkup(growth.Hold switch
            {
                FloodSpawnHold.Offspring => Loc.GetString("ks-flood-hold-offspring"),
                FloodSpawnHold.Population => Loc.GetString("ks-flood-hold-population"),
                FloodSpawnHold.Crowded => Loc.GetString("ks-flood-hold-crowded"),
                FloodSpawnHold.NoFloor => Loc.GetString("ks-flood-hold-floor"),
                _ => Loc.GetString("ks-flood-countdown", ("seconds", growth.SecondsLeft(_time.CurTime))),
            });
        }
    }

    // A conversion, a carrier burst or carpet spreading can add components
    // of the very type being enumerated. Process a stable batch each tick.
    private readonly List<(EntityUid, KsFloodFormComponent)> _forms = new();
    private readonly List<(EntityUid, KsBiomassComponent)> _structures = new();

    private void Snapshot<T>(List<(EntityUid, T)> batch) where T : Component
    {
        batch.Clear();
        var query = EntityQueryEnumerator<T>();
        while (query.MoveNext(out var uid, out var component))
            batch.Add((uid, component));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + TimeSpan.FromSeconds(0.5);
        UpdateScouts(now);
        UpdateReports(now);
        if (now >= _nextCoordination)
        {
            _nextCoordination = now + TimeSpan.FromSeconds(2);
            CoordinateHive();
        }

        Snapshot(_forms);
        foreach (var (uid, form) in _forms)
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !State.IsAlive(uid))
                continue;

            if (form.View is { } view && (TerminatingOrDeleted(view) || !OnCarpet(view) ||
                !OnCarpet(uid) || Containers.IsEntityOrParentInContainer(uid)))
                EndView(uid, form);

            if (form.Silenced && now >= _recoverAt)
                Recover(uid, form);

            if (form.Form == FloodForm.Infector)
                UpdateInfector((uid, form), now);
            else if (form.Form == FloodForm.Combat)
                UpdateCombat(uid, form, now);

            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (form.Form == FloodForm.Carrier && ShouldRupture(uid))
            {
                RunHiveActions(uid, form);
                continue;
            }

            if (now < form.NextBuild || Containers.IsEntityOrParentInContainer(uid))
                continue;

            form.NextBuild = now + TimeSpan.FromSeconds(5);
            if (!Buckle.IsBuckled(uid) && !_standing.IsDown(uid) && OnCarpet(uid))
                _damage.HealEvenly(uid, -2.5f);

            if (form.Form is FloodForm.Constructor or FloodForm.Overseer)
            {
                if (IsAutonomous(uid))
                    RunHiveActions(uid, form);

                form.ProductionStarted = true;
            }
        }

        Snapshot(_structures);
        foreach (var (uid, mass) in _structures)
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            var transform = Transform(uid);
            if (!transform.Anchored || transform.GridUid is not { } grid ||
                !TryComp<MapGridComponent>(grid, out var map) ||
                !MapSystem.TryGetTileRef(grid, map, transform.Coordinates, out var floor) ||
                floor.Tile.IsEmpty || _turf.IsSpace(floor))
            {
                QueueDel(uid);
                continue;
            }

            if (mass.Floor)
            {
                if (mass.Seed is { } root)
                {
                    if (TerminatingOrDeleted(root))
                        QueueDel(uid);
                }
                else if (now >= mass.NextSpread)
                {
                    mass.NextSpread = now + TimeSpan.FromSeconds(_random.Next(5, 11));
                    SpreadFloor(uid);
                }

                continue;
            }

            if (mass.BurstAt is { } burst && now >= burst)
            {
                mass.BurstAt = null;
                if (SpawnSwarm(uid, 4) > 0)
                {
                    _audio.PlayPvs(Burst, transform.Coordinates);
                    QueueDel(uid);
                }

                continue;
            }

            if (!TryComp<KsFloodGrowthComponent>(uid, out var growth))
                continue;

            if (now >= growth.NextGas)
            {
                growth.NextGas = now + TimeSpan.FromSeconds(10);
                _atmos.GetTileMixture(uid, excite: true)?.AdjustMoles(Gas.Ammonia, 3.5f);
            }

            if (now >= mass.NextSpread)
            {
                mass.NextSpread = now + TimeSpan.FromSeconds(30);
                _atmos.GetTileMixture(uid, excite: true)?.AdjustMoles(Gas.NitrousOxide, 5.5f);
                if (!HasEnoughCarpet(uid, 12))
                    SpreadAround(uid, 1);
            }

            if (now < growth.NextSpawn - WarningDelay)
                continue;

            // Freeze the displayed clock while capped. Retry on the server
            // without shifting the networked deadline on every update.
            var hold = GetSpawnHold(uid, growth);
            if (hold != FloodSpawnHold.None)
            {
                if (growth.Hold != hold)
                {
                    if (growth.Warned)
                        RemCompDeferred<JitteringComponent>(uid);
                    growth.Hold = hold;
                    growth.Warned = false;
                    Dirty(uid, growth);
                }

                continue;
            }

            if (!growth.Warned)
            {
                _popup.PopupEntity(KsPopupMessage.Create("ks-flood-warning"), uid);
                growth.Hold = FloodSpawnHold.None;
                _jitter.AddJitter(uid, 2f, 5f);
                growth.Warned = true;
                growth.NextSpawn = now + WarningDelay;
                Dirty(uid, growth);
            }
            else if (now >= growth.NextSpawn)
            {
                growth.Warned = false;
                RemCompDeferred<JitteringComponent>(uid);
                growth.NextSpawn = now + CarrierDelay;
                growth.Offspring.Add(SpawnAtPosition(Carrier, transform.Coordinates));
                Dirty(uid, growth);
            }
        }
    }

    private FloodSpawnHold GetSpawnHold(EntityUid uid, KsFloodGrowthComponent growth)
    {
        growth.Offspring.RemoveAll(child => TerminatingOrDeleted(child) || State.IsDead(child));
        if (growth.Offspring.Count >= 3)
            return FloodSpawnHold.Offspring;
        if (!CanSpawn(false))
            return FloodSpawnHold.Population;

        var transform = Transform(uid);
        if (transform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map) ||
            !MapSystem.TryGetTileRef(grid, map, transform.Coordinates, out var tile) ||
            tile.Tile.IsEmpty)
            return FloodSpawnHold.NoFloor;

        var nearby = 0;
        foreach (var other in _lookup.GetEntitiesInRange(transform.Coordinates, 7f))
        {
            if (!EntityManager.IsQueuedForDeletion(other) && HasComp<KsFloodFormComponent>(other) &&
                State.IsAlive(other) && ++nearby >= 3)
                return FloodSpawnHold.Crowded;
        }

        return FloodSpawnHold.None;
    }

    // Walk only the connected tiles belonging to this seed. A wall or a gap
    // in the carpet cannot carry growth to the other side of a bulkhead.
    private void SpreadFloor(EntityUid seed)
    {
        var xform = Transform(seed);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var origin = MapSystem.TileIndicesFor(grid, map, xform.Coordinates);
        var frontier = new Queue<Vector2i>();
        var visited = new HashSet<Vector2i> { default };
        frontier.Enqueue(default);
        var start = _random.Next(Neighbours.Length);
        while (frontier.TryDequeue(out var current))
        {
            for (var i = 0; i < Neighbours.Length; i++)
            {
                var offset = current + Neighbours[(i + start) % Neighbours.Length];
                if (Math.Abs(offset.X) > 3 || Math.Abs(offset.Y) > 3 || !visited.Add(offset))
                    continue;

                var connected = false;
                var blocked = false;
                foreach (var item in MapSystem.GetAnchoredEntities(grid, map, origin + offset))
                {
                    if (BlocksGrowth(item))
                        blocked = true;
                    if (TryComp<KsBiomassComponent>(item, out var tile) && tile.Floor && tile.Seed == seed)
                        connected = true;
                }

                if (blocked)
                    continue;
                if (connected)
                    frontier.Enqueue(offset);
                else if (Build(seed, Floor, offset, seed))
                    return;
            }
        }
    }
}
