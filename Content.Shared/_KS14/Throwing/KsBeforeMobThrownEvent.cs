namespace Content.Shared._KS14.Throwing;

/// <summary>
///     Raised on a mob that <see cref="KsMobThrowSystem"/> is about to throw, once it has found that it may: whatever has
///         hold of the mob lets go here.
/// </summary>
[ByRefEvent]
public readonly record struct KsBeforeMobThrownEvent;
