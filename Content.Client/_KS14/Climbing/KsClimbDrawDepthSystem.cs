using Content.Client._KS14.SpriteDepth;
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
///     A contributor to <see cref="KsDrawDepthSystem"/>, which keeps the base depth that death, lying down and buckling
///         change too.
/// </remarks>
public sealed partial class KsClimbDrawDepthSystem : EntitySystem
{
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    [SubscribeLocalEvent]
    private void OnSurfacesChanged(Entity<KsClimbSurfacesComponent> entity, ref KsClimbSurfacesChangedEvent args)
    {
        _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnSurfacesHandleState(Entity<KsClimbSurfacesComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnSurfacesShutdown(Entity<KsClimbSurfacesComponent> entity, ref ComponentShutdown args)
    {
        if (!Terminating(entity))
            _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnSurfacesAppearanceChange(Entity<KsClimbSurfacesComponent> entity, ref AppearanceChangeEvent args)
    {
        _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnGetDrawDepth(Entity<KsClimbSurfacesComponent> entity, ref KsGetDrawDepthEvent args)
    {
        // Still there while it shuts down, and no longer standing on anything.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        foreach (var climbableUid in entity.Comp.Climbables)
        {
            if (_spriteQuery.TryComp(climbableUid, out var climbableSpriteComponent))
                args.RaiseTo(climbableSpriteComponent.DrawDepth + 1);
        }
    }
}
