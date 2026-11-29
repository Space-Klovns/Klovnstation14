using Content.Client._KS14.Standing;
using Content.Client.DamageState;
using Content.Shared._KS14.Climbing;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Climbing;

/// <summary>
///     Draws a climber over the highest climbable it stands on now (<see cref="KsClimbSurfacesComponent"/>): walked from
///         a table onto something drawn higher, a hull included, it is drawn over that. Its own depth comes back when
///         nothing it stands on is drawn at or above it.
/// </summary>
/// <remarks>
///     The raise is laid over a base depth (<see cref="KsClimbDrawDepthComponent.OriginalDrawDepth"/>) that other systems
///         keep changing: <see cref="DamageStateVisualizerSystem"/> drops a corpse to <c>DeadMobs</c>, saving the depth
///         it had, and puts that back on revival; <see cref="KsDownedDrawDepthSystem"/> does the same for lying down.
///         So that neither saves the raise as the mob's own depth, the raise is taken off before they look
///         (<see cref="KsClimbDrawDepthBaseSystem"/>) and laid again after, over whatever base they left. A mob that dies on a hull and is revived on the floor is drawn at its own depth again.
/// </remarks>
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

    /// <summary>
    ///     Whatever appearance handlers ran meanwhile saw the base depth (<see cref="KsClimbDrawDepthBaseSystem"/>) and
    ///         may have changed it: the depth they left is the new base, and the raise goes back over it.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnSurfacesAppearanceChange(Entity<KsClimbSurfacesComponent> entity, ref AppearanceChangeEvent args)
    {
        if (!_drawDepthQuery.TryComp(entity, out var drawDepthComponent) ||
            !_spriteQuery.TryComp(entity, out var spriteComponent))
            return;

        if (spriteComponent.DrawDepth != drawDepthComponent.AppliedDrawDepth)
            drawDepthComponent.OriginalDrawDepth = spriteComponent.DrawDepth;

        Apply(entity);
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

        drawDepthComponent.AppliedDrawDepth = highest.Value + 1;
        _spriteSystem.SetDrawDepth((entity.Owner, spriteComponent), drawDepthComponent.AppliedDrawDepth);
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
///     Takes a climber's raise off before the appearance handlers that save and restore draw depths look at it, so they
///         see its own depth; <see cref="KsClimbDrawDepthSystem"/> lays it again after them.
/// </summary>
/// <remarks>
///     A system of its own because one system's subscriptions to an event must all be ordered alike, and this one runs
///         before <see cref="DamageStateVisualizerSystem"/> and <see cref="KsDownedDrawDepthSystem"/> while the other runs
///         after them.
/// </remarks>
public sealed partial class KsClimbDrawDepthBaseSystem : EntitySystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    [SubscribeLocalEvent(before: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnAppearanceChange(Entity<KsClimbDrawDepthComponent> entity, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is not { } spriteComponent || spriteComponent.DrawDepth != entity.Comp.AppliedDrawDepth)
            return;

        _spriteSystem.SetDrawDepth((entity.Owner, spriteComponent), entity.Comp.OriginalDrawDepth);
    }
}

/// <summary>
///     On a climber drawn over what it stands on, on this client: the draw depth it would have otherwise, and the one it
///         is drawn at.
/// </summary>
[RegisterComponent, Access(typeof(KsClimbDrawDepthSystem), typeof(KsClimbDrawDepthBaseSystem))]
public sealed partial class KsClimbDrawDepthComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public int OriginalDrawDepth;

    [ViewVariables(VVAccess.ReadOnly)]
    public int AppliedDrawDepth;
}
