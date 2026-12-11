using Content.Shared._KS14.Elevation;
using Content.Shared.Mobs.Components;
using Robust.Client.GameObjects;

namespace Content.Client._KS14.Elevation;

/// <summary>
///     Draws an item put down last over the items it landed on, and a mob on top of a surface raised (an item isn't);
///         how far up is <see cref="KsElevationLiftSystem"/>'s.
/// </summary>
public sealed partial class KsElevationSystem : KsSharedElevationSystem
{
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    /// <summary>
    ///     The item put down last is drawn over the others at its depth, wherever on screen it is, as one put down on a
    ///         pile is on top of it. Only one put down: one pulled or kicked along keeps sorting by its place on screen.
    /// </summary>
    protected override void ItemPutDown(EntityUid itemUid)
    {
        if (_spriteQuery.TryComp(itemUid, out var spriteComponent))
            spriteComponent.RenderOrder = EntityManager.CurrentTick.Value;
    }

    [SubscribeLocalEvent]
    private void OnKsElevationChanged(Entity<KsElevationComponent> entity, ref KsElevationChangedEvent args)
    {
        RefreshLift(entity, snap: false);
    }

    /// <summary>
    ///     An entity this client is only now told of (come into view, or after connecting) is already up there, rather
    ///         than seen to climb.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnElevationHandleState(Entity<KsElevationComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        RefreshLift(entity, snap: LifeStage(entity) < EntityLifeStage.Initialized);
    }

    private void RefreshLift(Entity<KsElevationComponent> entity, bool snap)
    {
        // Lowering is KsElevationLiftApplySystem's, which takes the lift away once it has eased down.
        if (entity.Comp.Height <= 0f || !_mobStateQuery.HasComp(entity))
            return;

        if (EnsureComp<KsElevationLiftComponent>(entity, out var liftComponent) || !snap)
            return;

        liftComponent.Height = entity.Comp.Height;
    }
}
