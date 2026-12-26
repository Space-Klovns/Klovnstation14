using Robust.Shared.Map;

namespace Content.Client._KS14.Graphics;

/// <summary>
///     Enumerates every unpaused entity with a component that is on one map, for overlays: a viewport is rendered once
///         per map in a z-level stack, and world coordinates are shared between maps, so an overlay that doesn't check the
///         map draws an entity over whatever is at the same place on every other.
/// </summary>
public struct KsMapEntityEnumerator<TComp>(IEntityManager entityManager, MapId mapId) where TComp : IComponent
{
    private EntityQueryEnumerator<TComp, TransformComponent> _enumerator = entityManager.EntityQueryEnumerator<TComp, TransformComponent>();

    public bool MoveNext(out EntityUid uid, out TComp component, out TransformComponent transformComponent)
    {
        while (_enumerator.MoveNext(out uid, out component!, out transformComponent!))
        {
            if (transformComponent.MapID == mapId)
                return true;
        }

        return false;
    }
}

public static class KsMapEntityEnumeratorExtensions
{
    /// <inheritdoc cref="KsMapEntityEnumerator{TComp}"/>
    public static KsMapEntityEnumerator<TComp> KsEntitiesOnMap<TComp>(this IEntityManager entityManager, MapId mapId) where TComp : IComponent
        => new(entityManager, mapId);

    /// <summary>
    ///     Whether <see cref="KsEntitiesOnMap{TComp}"/> has anything, for an overlay's <c>BeforeDraw</c>.
    /// </summary>
    public static bool KsAnyOnMap<TComp>(this IEntityManager entityManager, MapId mapId) where TComp : IComponent
        => entityManager.KsEntitiesOnMap<TComp>(mapId).MoveNext(out _, out _, out _);
}
