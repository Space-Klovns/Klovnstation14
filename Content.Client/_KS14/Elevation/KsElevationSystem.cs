using Content.Client._KS14.SpriteDepth;
using Content.Client._KS14.Standing;
using Content.Client.DamageState;
using Content.Shared._KS14.Elevation;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Elevation;

/// <summary>
///     Draws an item or climber over the surfaces it is on top of and under those it is under, as a contributor to
///         <see cref="KsDrawDepthSystem"/>, and an item that moved last over the items it landed on. How far up it is drawn
///         is <see cref="KsElevationLiftSystem"/>'s.
/// </summary>
public sealed partial class KsElevationSystem : KsSharedElevationSystem
{
    [Dependency] private KsDrawDepthSystem _drawDepthSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    /// <summary>
    ///     The item that moved last is drawn over the others at its depth, wherever on screen it is, as one put down on
    ///         a pile is on top of it. Dropping from a hand does the same (<c>HandsSystem.DoDrop</c>).
    /// </summary>
    protected override void ItemMoved(EntityUid itemUid)
    {
        if (_spriteQuery.TryComp(itemUid, out var spriteComponent))
            spriteComponent.RenderOrder = EntityManager.CurrentTick.Value;
    }

    [SubscribeLocalEvent]
    private void OnKsElevationChanged(Entity<KsElevationComponent> entity, ref KsElevationChangedEvent args)
    {
        RefreshVisuals(entity);
    }

    [SubscribeLocalEvent]
    private void OnElevationHandleState(Entity<KsElevationComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        RefreshVisuals(entity);
    }

    private void RefreshVisuals(Entity<KsElevationComponent> entity)
    {
        _drawDepthSystem.Refresh(entity.Owner);

        // Lowering is KsElevationLiftApplySystem's, which takes the lift away once it has eased down.
        if (entity.Comp.Height > 0f)
            EnsureComp<KsElevationLiftComponent>(entity);
    }

    [SubscribeLocalEvent]
    private void OnElevationShutdown(Entity<KsElevationComponent> entity, ref ComponentShutdown args)
    {
        if (!Terminating(entity))
            _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent(after: [typeof(DamageStateVisualizerSystem), typeof(KsDownedDrawDepthSystem)])]
    private void OnElevationAppearanceChange(Entity<KsElevationComponent> entity, ref AppearanceChangeEvent args)
    {
        _drawDepthSystem.Refresh(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsElevationComponent> entity, ref KsGetDrawDepthEvent args)
    {
        // Still there while it shuts down, and no longer on or under anything.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        // Up against something higher than it is: drawn under that, and over nothing that would put it back over that,
        //      as the steps it is part way up, at a table's depth.
        var ceiling = int.MaxValue;
        foreach (var surfaceUid in entity.Comp.Behind)
        {
            if (_spriteQuery.TryComp(surfaceUid, out var surfaceSpriteComponent))
                ceiling = Math.Min(ceiling, surfaceSpriteComponent.DrawDepth - 1);
        }

        if (ceiling != int.MaxValue)
            args.LimitBelow(ceiling);

        foreach (var surfaceUid in entity.Comp.Above)
        {
            if (_spriteQuery.TryComp(surfaceUid, out var surfaceSpriteComponent) && surfaceSpriteComponent.DrawDepth + 1 <= ceiling)
                args.RaiseTo(surfaceSpriteComponent.DrawDepth + 1);
        }

        // Stepping down off its edge, still drawn over it.
        foreach (var surfaceUid in entity.Comp.Leaving)
        {
            if (_spriteQuery.TryComp(surfaceUid, out var surfaceSpriteComponent) && surfaceSpriteComponent.DrawDepth + 1 <= ceiling)
                args.RaiseTo(surfaceSpriteComponent.DrawDepth + 1);
        }

        foreach (var surfaceUid in entity.Comp.Below)
        {
            if (_spriteQuery.TryComp(surfaceUid, out var surfaceSpriteComponent))
                args.LimitBelow(surfaceSpriteComponent.DrawDepth - 1);
        }
    }
}
