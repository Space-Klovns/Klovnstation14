using Content.Shared._KS14.Climbing;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Climbing;

/// <summary>
///     Draws a climber over the highest climbable it stands on now (<see cref="KsClimbSurfacesComponent"/>): walked from
///         a table onto something drawn higher, a hull included, it is drawn over that. Its own depth comes back when
///         nothing it stands on is drawn at or above it.
/// </summary>
public sealed partial class KsClimbDrawDepthSystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [Dependency] private EntityQuery<KsClimbDrawDepthComponent> _drawDepthQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    [SubscribeLocalEvent]
    private void OnSurfacesChanged(Entity<KsClimbSurfacesComponent> entity, ref KsClimbSurfacesChangedEvent args)
    {
        Apply(entity);
    }

    [SubscribeLocalEvent]
    private void OnSurfacesHandleState(Entity<KsClimbSurfacesComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        Apply(entity);
    }

    [SubscribeLocalEvent]
    private void OnSurfacesShutdown(Entity<KsClimbSurfacesComponent> entity, ref ComponentShutdown args)
    {
        Restore(entity.Owner);
    }

    private void Apply(Entity<KsClimbSurfacesComponent> entity)
    {
        if (!_spriteQuery.TryComp(entity, out var spriteComponent))
            return;

        int? highest = null;
        foreach (var climbableUid in entity.Comp.Climbables)
        {
            if (_spriteQuery.TryComp(climbableUid, out var climbableSpriteComponent) &&
                (highest == null || climbableSpriteComponent.DrawDepth > highest.Value))
            {
                highest = climbableSpriteComponent.DrawDepth;
            }
        }

        var drawDepthComponent = _drawDepthQuery.CompOrNull(entity);
        var original = drawDepthComponent?.OriginalDrawDepth ?? spriteComponent.DrawDepth;
        if (highest == null || highest.Value + 1 <= original)
        {
            Restore(entity.Owner);
            return;
        }

        if (drawDepthComponent == null)
        {
            drawDepthComponent = AddComp<KsClimbDrawDepthComponent>(entity);
            drawDepthComponent.OriginalDrawDepth = original;
        }

        _spriteSystem.SetDrawDepth((entity.Owner, spriteComponent), highest.Value + 1);
    }

    private void Restore(EntityUid uid)
    {
        if (!_drawDepthQuery.TryComp(uid, out var drawDepthComponent))
            return;

        if (_spriteQuery.TryComp(uid, out var spriteComponent))
            _spriteSystem.SetDrawDepth((uid, spriteComponent), drawDepthComponent.OriginalDrawDepth);

        RemComp(uid, drawDepthComponent);
    }
}

/// <summary>
///     On a climber drawn over what it stands on, on this client: the draw depth it had before.
/// </summary>
[RegisterComponent, Access(typeof(KsClimbDrawDepthSystem))]
public sealed partial class KsClimbDrawDepthComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public int OriginalDrawDepth;
}
