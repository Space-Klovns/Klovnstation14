using Content.Shared.Eye;
using Content.Shared.Ghost;
using Robust.Server.GameStates;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Lets ghosts see who is in the pipes. A crawler's own player is sent them and what they carry, and nobody else is
/// sent anything.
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

    // The layer of the holder passes to everything the crawler carries, their actions among it, while a player is only
    // ever sent their own entity and its parents regardless of layers. The mask given here is not the session's: besides
    // these entities it only applies to PVS overrides, so nobody else in the pipes is sent with it.
    [SubscribeLocalEvent]
    private void OnExpandPvs(Entity<KsVentTravellerComponent> entity, ref ExpandPvsEvent args)
    {
        if (args.Session.AttachedEntity != entity.Owner)
            return;

        args.RecursiveEntities ??= new List<EntityUid>();
        args.RecursiveEntities.Add(entity);
        args.VisMask |= (int)VisibilityFlags.KsVents;
    }
}
