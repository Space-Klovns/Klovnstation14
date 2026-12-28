using Content.Shared._KS14.Player;
using Content.Shared._KS14.Sprite;
using Robust.Shared.Player;

namespace Content.Server._KS14.Sprite;

public sealed partial class KsSpriteTransitionSystem : KsSharedSpriteTransitionSystem
{
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    public override void PlayMove(EntityUid uid, KsSpriteOrigin from, KsSpriteTransition? departure, KsSpriteTransition? arrival)
    {
        if (departure == null && arrival == null)
            return;

        // Everyone who sees either end, from their body or any other view point, including whoever moved: the server
        //      can't tell whether their client predicted it.
        var filter = Filter.Empty()
            .AddPlayersByView(_transformSystem.ToMapCoordinates(from.Coordinates), EntityManager)
            .AddPlayersByView(_transformSystem.GetMapCoordinates(uid), EntityManager);
        RaiseNetworkEvent(new KsSpriteTransitionEvent(GetNetEntity(uid), GetNetCoordinates(from.Coordinates), from.Rotation, departure, arrival), filter);
    }
}
