using Content.Shared.Inventory;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     Raised on a <see cref="KsShoveObstacleComponent"/> when someone is shoved into it, before the default
///         knockdown. Handle it to replace what happens, such as a glass table breaking or a locker swallowing them.
/// </summary>
[ByRefEvent]
public record struct KsShoveCollideEvent(EntityUid Shover, EntityUid Target, EntityUid Obstacle)
{
    public bool Handled;
}

/// <summary>
///     Raised on the shoved entity once per shove, before it is resolved. Handle it to replace the shove entirely,
///         popups included, as a grab does to pin its victim.
/// </summary>
[ByRefEvent]
public record struct KsShoveAttemptEvent(EntityUid Shover, EntityUid Target)
{
    public bool Handled;
}

/// <summary>
///     Raised on someone to ask whether anything they wear (outside the pockets) or hold stops a shove, relayed to their
///         worn and held items. A handler sets <see cref="Immune"/>; it doesn't weigh whether they are standing.
///     A pure question: handlers change only the event.
/// </summary>
[ByRefEvent]
public record struct KsGetShoveImmunityEvent : IInventoryRelayEvent
{
    public bool Immune;

    SlotFlags IInventoryRelayEvent.TargetSlots => SlotFlags.WITHOUT_POCKET;
}

/// <summary>
///     Raised on someone down and already kicked over, to ask whether a shove can knock things out of their hands.
///     <see cref="Allowed"/> starts from the data: true against a wall (<c>ComplexShoveComponent.DisarmAgainstWalls</c>)
///         or an obstacle with <c>KsShoveObstacleComponent.DisarmsAgainst</c>. Change it to make something else count.
///     A pure question: handlers change only the event.
/// </summary>
[ByRefEvent]
public record struct KsCanShoveDisarmEvent(EntityUid Shover, EntityUid Target, EntityUid? Obstacle, bool Allowed)
{
    public bool Allowed = Allowed;
}

/// <summary>
///     Raised on the shoved entity once a shove has been resolved.
/// </summary>
[ByRefEvent]
public readonly record struct KsShovedEvent(EntityUid Shover, EntityUid Target, KsShoveOutcome Outcome, EntityUid? Obstacle);

public enum KsShoveOutcome : byte
{
    /// <summary>
    ///     Nothing behind them: pushed away and staggered.
    /// </summary>
    Pushed,

    /// <summary>
    ///     Shoved into a <see cref="KsShoveObstacleComponent"/>.
    /// </summary>
    Obstacle,

    /// <summary>
    ///     Shoved against a wall or something else solid.
    /// </summary>
    Blocked,

    /// <summary>
    ///     Already down, and kicked onto their side.
    /// </summary>
    Paralyzed,

    /// <summary>
    ///     Already kicked over, and made to drop everything they hold.
    /// </summary>
    Disarmed,

    /// <summary>
    ///     Something else took the shove, through <see cref="KsShoveAttemptEvent"/>.
    /// </summary>
    Handled,

    /// <summary>
    ///     Buckled to something: the shove did nothing to them.
    /// </summary>
    Unmoved,

    /// <summary>
    ///     Wearing or holding something shove immune: the shove did nothing to them.
    /// </summary>
    Resisted,
}
