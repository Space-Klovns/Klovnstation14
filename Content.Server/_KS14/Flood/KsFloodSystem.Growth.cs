using Content.Server.Atmos.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos;
using Content.Shared.Humanoid;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;

    private void RunBuilderActions(EntityUid uid, KsFloodFormComponent form)
    {
        var canAct = _blocker.CanInteract(uid, null);
        foreach (var action in _actions.GetActions(uid))
        {
            if (!_actions.ValidAction(action) ||
                _actions.GetEvent(action.Owner) is not KsFloodActionEvent { Ability: FloodAbility.Floor or FloodAbility.Infectors } ev)
                continue;

            // A fresh AI waits one production cycle. Ghosts taking over the
            // same body inherit the remaining delay on the granted action.
            if (ev.Ability == FloodAbility.Infectors && !form.ProductionStarted)
                _actions.StartUseDelay((action, action));
            else if (canAct)
                _actions.PerformAction(uid, action, ev, predicted: false);
        }
    }

    // Airtight is server-only. Keep that additional veto for mapped obstructions.
    protected override bool BlocksGrowth(EntityUid item)
        => HasComp<AirtightComponent>(item) || base.BlocksGrowth(item);

    protected override bool TryChangeHive(EntityUid uid, FloodAbility ability)
    {
        switch (ability)
        {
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
                Spawn(Infector, Transform(uid).Coordinates);
                return true;
            case FloodAbility.Builders when CanSpawn(false):
                Spawn(Constructor, Transform(uid).Coordinates);
                return true;
            default:
                return false;
        }
    }

    [SubscribeLocalEvent]
    private void OnBiomassInit(Entity<KsBiomassComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextSpawn = _time.CurTime + TimeSpan.FromSeconds(120);
        ent.Comp.NextSpread = _time.CurTime + TimeSpan.FromSeconds(ent.Comp.Floor ? _random.Next(5, 11) : 30);
        ent.Comp.NextGas = _time.CurTime + TimeSpan.FromSeconds(10);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + TimeSpan.FromSeconds(0.5);
        var forms = EntityQueryEnumerator<KsFloodFormComponent>();
        while (forms.MoveNext(out var uid, out var form))
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !State.IsAlive(uid))
                continue;

            if (form.Silenced && now >= _recoverAt)
                Recover(uid, form);

            if (form.Form == FloodForm.Infector)
                UpdateInfector((uid, form), now);

            if (now < form.NextBuild || Containers.IsEntityInContainer(uid))
                continue;

            form.NextBuild = now + TimeSpan.FromSeconds(5);
            var transform = Transform(uid);
            if (transform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var map))
            {
                foreach (var item in MapSystem.GetAnchoredEntities(grid, map, transform.Coordinates))
                {
                    if (TryComp<KsBiomassComponent>(item, out var mass) && mass.Floor)
                    {
                        _damage.HealEvenly(uid, -2);
                        break;
                    }
                }
            }

            if (form.Form is FloodForm.Constructor or FloodForm.Overseer)
            {
                if (IsAutonomous(uid))
                    RunBuilderActions(uid, form);

                form.ProductionStarted = true;
            }
        }

        var structures = EntityQueryEnumerator<KsBiomassComponent>();
        while (structures.MoveNext(out var uid, out var mass))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            var transform = Transform(uid);
            if (!transform.Anchored || transform.GridUid == null)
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

            if (mass.Spores)
            {
                foreach (var target in _lookup.GetEntitiesInRange(transform.Coordinates, 0.45f))
                {
                    if (!HasComp<HumanoidProfileComponent>(target) || !State.IsAlive(target))
                        continue;

                    SpawnSwarm(transform.Coordinates, 3);
                    QueueDel(uid);
                    break;
                }
            }

            if (!mass.Growth)
                continue;

            if (now >= mass.NextGas)
            {
                mass.NextGas = now + TimeSpan.FromSeconds(10);
                _atmos.GetTileMixture(uid, excite: true)?.AdjustMoles(Gas.Ammonia, 2f);
            }

            if (now >= mass.NextSpread)
            {
                mass.NextSpread = now + TimeSpan.FromSeconds(30);
                _atmos.GetTileMixture(uid, excite: true)?.AdjustMoles(Gas.NitrousOxide, 4f);
                foreach (var offset in Neighbours)
                    Build(uid, Floor, offset);
            }

            if (now < mass.NextSpawn - TimeSpan.FromSeconds(10))
                continue;

            if (!NestReady(uid, mass))
            {
                // When a population cap clears the crew still get the full warning.
                mass.Warned = false;
                mass.NextSpawn = now + TimeSpan.FromSeconds(12);
                continue;
            }

            if (!mass.Warned)
            {
                _popup.PopupEntity(KsPopupMessage.Create("ks-flood-warning"), uid);
                mass.Warned = true;
                mass.NextSpawn = now + TimeSpan.FromSeconds(10);
            }
            else if (now >= mass.NextSpawn)
            {
                mass.Warned = false;
                mass.NextSpawn = now + TimeSpan.FromSeconds(120);
                mass.Offspring.Add(Spawn(Carrier, transform.Coordinates));
            }
        }
    }

    private bool NestReady(EntityUid uid, KsBiomassComponent mass)
    {
        mass.Offspring.RemoveAll(child => TerminatingOrDeleted(child) || State.IsDead(child));
        if (mass.Offspring.Count >= 3 || !CanSpawn(false))
            return false;

        var nearby = 0;
        foreach (var other in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, 7f))
        {
            if (HasComp<KsFloodFormComponent>(other) && State.IsAlive(other) && ++nearby >= 3)
                return false;
        }

        return true;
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
