namespace Content.Shared._KS14.ZLevel;

/// <summary>
///     Raised on a z-level whose <see cref="KsZLevelComponent.Depth"/> has just changed.
/// </summary>
/// <remarks>
///     This exists because anything that has to react to a depth change lives behind a different component's
///         <see cref="AccessAttribute"/> than the one that owns Depth - transiting entities most of all, whose
///         height is stored as a fraction of it.
/// </remarks>
[ByRefEvent]
public readonly record struct KsZLevelDepthChangedEvent(float PreviousDepth, float Depth);

/// <summary>
///     Broadcast on a client when a z-level's replicated state arrives: its stack or its depth may have changed.
/// </summary>
/// <remarks>
///     Exists for UI that lists a stack, which has to refresh on change and not every frame. It may be raised without
///         anything having changed, so listeners should only mark themselves dirty.
/// </remarks>
[ByRefEvent]
public readonly record struct KsZLevelStackChangedEvent(EntityUid Map);
