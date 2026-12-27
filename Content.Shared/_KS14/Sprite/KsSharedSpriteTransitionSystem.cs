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
    ///     Where <paramref name="uid"/> is now. Call before moving it, for <see cref="PlayMove"/>: the move changes
    ///         its rotation, and on a client its leaving PVS may reset it before the server's word of the move arrives.
    /// </summary>
    public KsSpriteOrigin GetOrigin(EntityUid uid)
    {
        var transformComponent = Transform(uid);
        return new KsSpriteOrigin(transformComponent.Coordinates, transformComponent.LocalRotation);
    }

    /// <summary>
    ///     Call after moving <paramref name="uid"/> from <paramref name="from"/>. Either half may be null.
    ///         In predicted code, call it on both sides.
    /// </summary>
    public abstract void PlayMove(EntityUid uid, KsSpriteOrigin from, KsSpriteTransition? departure, KsSpriteTransition? arrival);
}

/// <summary>
///     Where something was before a move: <paramref name="Rotation"/> is relative to the parent in
///         <paramref name="Coordinates"/>, so it holds on a turned grid.
/// </summary>
public readonly record struct KsSpriteOrigin(EntityCoordinates Coordinates, Angle Rotation);

/// <summary>
///     The server telling clients to show a move (<see cref="KsSharedSpriteTransitionSystem.PlayMove"/>).
/// </summary>
[Serializable, NetSerializable]
public sealed class KsSpriteTransitionEvent(NetEntity netEntity, NetCoordinates from, Angle fromRotation, KsSpriteTransition? departure, KsSpriteTransition? arrival) : EntityEventArgs
{
    public readonly NetEntity NetEntity = netEntity;
    public readonly NetCoordinates From = from;
    public readonly Angle FromRotation = fromRotation;
    public readonly KsSpriteTransition? Departure = departure;
    public readonly KsSpriteTransition? Arrival = arrival;
}
