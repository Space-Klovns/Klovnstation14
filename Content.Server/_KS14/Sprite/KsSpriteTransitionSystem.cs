using Content.Shared._KS14.Sprite;
using Robust.Shared.Player;

namespace Content.Server._KS14.Sprite;

public sealed partial class KsSpriteTransitionSystem : KsSharedSpriteTransitionSystem
{
    public override void PlayMove(EntityUid uid, KsSpriteOrigin from, KsSpriteTransition? departure, KsSpriteTransition? arrival)
    {
        if (departure == null && arrival == null)
            return;

        // Everyone at either end, including whoever moved: the server can't tell whether their client predicted it.
        var filter = Filter.Pvs(from.Coordinates, entityMan: EntityManager)
            .AddPlayersByPvs(Transform(uid).Coordinates, entityMan: EntityManager);
        RaiseNetworkEvent(new KsSpriteTransitionEvent(GetNetEntity(uid), GetNetCoordinates(from.Coordinates), from.Rotation, departure, arrival), filter);
    }
}
