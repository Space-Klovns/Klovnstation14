using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Sprite;

/// <summary>
///     Shows something that was moved at once as leaving where it was and arriving where it is. Visual only: nothing
///         waits for it.
/// </summary>
public abstract partial class KsSharedSpriteTransitionSystem : EntitySystem
{
    /// <summary>
    ///     Call after moving <paramref name="uid"/> from <paramref name="from"/>. Either half may be null.
    ///         In predicted code, call it on both sides.
    /// </summary>
    public abstract void PlayMove(EntityUid uid, EntityCoordinates from, KsSpriteTransition? departure, KsSpriteTransition? arrival);
}

/// <summary>
///     The server telling clients to show a move (<see cref="KsSharedSpriteTransitionSystem.PlayMove"/>).
/// </summary>
[Serializable, NetSerializable]
public sealed class KsSpriteTransitionEvent(NetEntity netEntity, NetCoordinates from, KsSpriteTransition? departure, KsSpriteTransition? arrival) : EntityEventArgs
{
    public readonly NetEntity NetEntity = netEntity;
    public readonly NetCoordinates From = from;
    public readonly KsSpriteTransition? Departure = departure;
    public readonly KsSpriteTransition? Arrival = arrival;
}
