using Content.Shared.Eye;
using Content.Shared.Ghost;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Lets ghosts see who is in the pipes. A crawler is always sent themselves, and nobody else is sent anything.
/// </summary>
public sealed partial class KsVentVisibilitySystem : EntitySystem
{
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;

    // GhostSystem has the directed subscription, and refreshes the mask.
    [SubscribeLocalEvent]
    private void OnGetVisMask(ref GetVisMaskEvent args)
    {
        if (_ghostQuery.CompOrNull(args.Entity) is { LifeStage: <= ComponentLifeStage.Running })
            args.VisibilityMask |= (int)VisibilityFlags.KsVents;
    }
}
