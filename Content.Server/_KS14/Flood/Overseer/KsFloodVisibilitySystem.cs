using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Eye;
using Content.Shared.Ghost;

namespace Content.Server._KS14.Flood.Overseer;

/// <summary>
/// Lets the Flood, its scouts and ghosts see what is on <see cref="VisibilityFlags.KsFlood"/>.
/// Nobody else is sent those entities, so a modified client cannot reveal them.
/// </summary>
public sealed partial class KsFloodVisibilitySystem : EntitySystem
{
    [Dependency] private SharedEyeSystem _eyeSystem = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<KsFloodViewComponent> _viewQuery = default!;

    // GhostSystem has the directed subscription for ghosts, and refreshes their mask.
    [SubscribeLocalEvent]
    private void OnGetVisMask(ref GetVisMaskEvent args)
    {
        if (IsRunning(_formQuery.CompOrNull(args.Entity)) || IsRunning(_viewQuery.CompOrNull(args.Entity)) ||
            IsRunning(_ghostQuery.CompOrNull(args.Entity)))
            args.VisibilityMask |= (int)VisibilityFlags.KsFlood;
    }

    [SubscribeLocalEvent]
    private void OnFormStartup(Entity<KsFloodFormComponent> entity, ref ComponentStartup args)
        => _eyeSystem.RefreshVisibilityMask(entity.Owner);

    [SubscribeLocalEvent]
    private void OnFormShutdown(Entity<KsFloodFormComponent> entity, ref ComponentShutdown args)
        => RefreshAfterShutdown(entity);

    // Not at startup: the mask is a data field of the eye, and a view on an uninitialized map must match its prototype.
    [SubscribeLocalEvent]
    private void OnViewMapInit(Entity<KsFloodViewComponent> entity, ref MapInitEvent args)
        => _eyeSystem.RefreshVisibilityMask(entity.Owner);

    [SubscribeLocalEvent]
    private void OnViewShutdown(Entity<KsFloodViewComponent> entity, ref ComponentShutdown args)
        => RefreshAfterShutdown(entity);

    private void RefreshAfterShutdown(EntityUid uid)
    {
        if (!Terminating(uid))
            _eyeSystem.RefreshVisibilityMask(uid);
    }

    /// <summary>
    /// A component that is shutting down is still found on its entity, but no longer counts.
    /// </summary>
    private static bool IsRunning(Component? component)
        => component is { LifeStage: <= ComponentLifeStage.Running };
}
