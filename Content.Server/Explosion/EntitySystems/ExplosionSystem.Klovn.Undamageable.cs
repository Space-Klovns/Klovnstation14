using Content.Server.Atmos.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Explosion;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    [Dependency] private EntityQuery<GodmodeComponent> _ksGodmodeQuery = default!;

    /// <summary>
    ///     How far inside a tile a static body has to reach to be on it. More than the skin the engine puts around shapes,
    ///         which has every wall reach a little way onto the tiles around it.
    /// </summary>
    private const float KsStaticTileInset = PhysicsConstants.PolygonRadius * 1.5f;

    /// <summary>
    ///     Whether no explosion of type <paramref name="explosionId"/> ever damages <paramref name="uid"/>, so that it must
    ///         not be expected to break it and go through.
    /// </summary>
    private bool KsIsUndamageable(EntityUid uid, ProtoId<ExplosionPrototype> explosionId)
    {
        return !_damageableQuery.TryGetComponent(uid, out var damageableComponent) ||
               damageableComponent.LifeStage > ComponentLifeStage.Running || // being removed
               _ksGodmodeQuery.TryGetComponent(uid, out var godmodeComponent) && godmodeComponent.LifeStage <= ComponentLifeStage.Running ||
               KsIsSpared(uid, explosionId);
    }

    [SubscribeLocalEvent]
    private void OnGodmodeStartup(Entity<GodmodeComponent> entity, ref ComponentStartup args) => KsUpdateBlocker(entity);

    [SubscribeLocalEvent]
    private void OnGodmodeShutdown(Entity<GodmodeComponent> entity, ref ComponentShutdown args) => KsUpdateBlocker(entity);

    [SubscribeLocalEvent]
    private void OnDamageableShutdown(Entity<DamageableComponent> entity, ref ComponentShutdown args) => KsUpdateBlocker(entity);

    /// <summary>
    ///     Works out again what it takes to get through the tile of <paramref name="uid"/>, if that blocks explosions.
    /// </summary>
    private void KsUpdateBlocker(EntityUid uid)
    {
        if (!_airtightQuery.TryGetComponent(uid, out var airtightComponent) ||
            !airtightComponent.AirBlocked ||
            TerminatingOrDeleted(uid))
            return;

        var transformComponent = Transform(uid);
        if (!transformComponent.Anchored ||
            transformComponent.GridUid is not { } gridUid ||
            !TryComp<MapGridComponent>(gridUid, out var gridComponent))
            return;

        UpdateAirtightMap(gridUid, gridComponent, _map.CoordinatesToTile(gridUid, gridComponent, transformComponent.Coordinates));
    }
}
