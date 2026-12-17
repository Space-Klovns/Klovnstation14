using Content.Server.Atmos.Components;
using Content.Shared._KS14.Flood;
using Content.Shared.Atmos;
using Content.Shared.Doors.Components;
using Content.Shared.Humanoid;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    private static readonly EntProtoId Floor = "KsFloodFloor";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId Door = "KsFloodDoor";
    private static readonly EntProtoId Membrane = "KsFloodMembrane";
    private static readonly EntProtoId Spores = "KsFloodSpores";

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [SubscribeLocalEvent]
    private void OnAbility(EntityUid uid, KsFloodFormComponent form, KsFloodActionEvent args)
    {
        if (args.Handled || !_state.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            _containers.IsEntityInContainer(uid))
            return;

        switch (args.Ability)
        {
            case FloodAbility.Constructor when form.Form == FloodForm.Combat:
                Replace(uid, Constructor);
                break;
            case FloodAbility.Carrier when form.Form is FloodForm.Combat or FloodForm.Constructor:
                Replace(uid, Carrier);
                break;
            case FloodAbility.Overseer when form.Form == FloodForm.Constructor:
                var query = EntityQueryEnumerator<KsFloodFormComponent>();
                while (query.MoveNext(out var other, out var component))
                {
                    if (component.Form == FloodForm.Overseer && _state.IsAlive(other))
                        return;
                }
                Replace(uid, Overseer);
                break;
            case FloodAbility.Rupture when form.Form == FloodForm.Carrier:
                Rupture(uid);
                break;
            case FloodAbility.Infectors when CanSpawn(true):
                Spawn(Infector, Transform(uid).Coordinates);
                break;
            case FloodAbility.Builders when form.Form == FloodForm.Overseer && CanSpawn(false):
                Spawn(Constructor, Transform(uid).Coordinates);
                break;
            case FloodAbility.Floor:
                args.Handled = Build(uid, Floor);
                return;
            case FloodAbility.Growth when form.Form == FloodForm.Overseer:
                args.Handled = Build(uid, Growth);
                foreach (var offset in Neighbours)
                    args.Handled |= Build(uid, Floor, offset);
                return;
            case FloodAbility.Wall:
                args.Handled = Build(uid, Wall);
                return;
            case FloodAbility.Door:
                args.Handled = Build(uid, Door);
                return;
            case FloodAbility.Membrane:
                args.Handled = Build(uid, Membrane);
                return;
            case FloodAbility.Spores:
                args.Handled = Build(uid, Spores);
                return;
            default:
                return;
        }

        args.Handled = true;
    }

    private bool Build(EntityUid uid, EntProtoId prototype, Vector2i offset = default)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = _map.TileIndicesFor(grid, map, xform.Coordinates) + offset;
        if (!_map.TryGetTileRef(grid, map, tile, out var floor) || floor.Tile.IsEmpty)
            return false;

        var covered = false;
        foreach (var item in _map.GetAnchoredEntities(grid, map, tile))
        {
            if (HasComp<AirtightComponent>(item) || HasComp<DoorComponent>(item))
                return false;

            if (!TryComp<KsBiomassComponent>(item, out var biomass))
                continue;

            if (!biomass.Floor || prototype == Floor)
                return false;

            covered = true;
        }

        var center = _map.GridTileToLocal(grid, map, tile);
        if (!covered && prototype != Floor)
            Spawn(Floor, center);

        Spawn(prototype, center);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnBiomassInit(Entity<KsBiomassComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextSpawn = _time.CurTime + TimeSpan.FromSeconds(120);
        ent.Comp.NextSpread = _time.CurTime + TimeSpan.FromSeconds(30);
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
            if (EntityManager.IsQueuedForDeletion(uid) || !_state.IsAlive(uid))
                continue;

            if (form.Form == FloodForm.Infector)
                UpdateInfector((uid, form), now);

            if (now < form.NextBuild || _containers.IsEntityInContainer(uid))
                continue;

            form.NextBuild = now + TimeSpan.FromSeconds(5);
            var transform = Transform(uid);
            if (transform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var map))
            {
                foreach (var item in _map.GetAnchoredEntities(grid, map, transform.Coordinates))
                {
                    if (TryComp<KsBiomassComponent>(item, out var mass) && mass.Floor)
                    {
                        _damage.HealEvenly(uid, -2);
                        break;
                    }
                }
            }

            if (form.Form is not (FloodForm.Constructor or FloodForm.Overseer) ||
                _mind.TryGetMind(uid, out _, out _))
                continue;

            Build(uid, Floor);
            if (now >= form.NextSpawn && CanSpawn(true))
            {
                form.NextSpawn = now + TimeSpan.FromSeconds(form.Form == FloodForm.Constructor ? 45 : 30);
                Spawn(Infector, transform.Coordinates);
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

            if (mass.Spores)
            {
                foreach (var target in _lookup.GetEntitiesInRange(transform.Coordinates, 0.45f))
                {
                    if (!HasComp<HumanoidProfileComponent>(target) || !_state.IsAlive(target))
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

            if (now >= mass.NextSpawn && CanSpawn(false))
            {
                mass.NextSpawn = now + TimeSpan.FromSeconds(120);
                Spawn(Carrier, transform.Coordinates);
            }
        }
    }
}
