namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     How many raid NPCs may shoot one target at once (<see cref="KsNpcFireTurnSystem"/>): a shot takes a turn on the target,
///         and the rest hold fire, and move, until one is free.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcFireTurnSettings
{
    /// <summary>
    ///     The most NPCs with fire turns that may shoot one target at once, this NPC included. Each counts every holder on
    ///         the target, of whatever kind, against its own number.
    /// </summary>
    [DataField]
    public int MaxShooters = 2;

    /// <summary>
    ///     How long a turn stays taken after its holder's last shot. A holder that stops firing (out of sight, reloading,
    ///         holding for a friend in the way) gives its turn up this long after; one that dies, is deleted, stops fighting
    ///         or shoots at something else gives it up at once.
    /// </summary>
    [DataField]
    public TimeSpan HoldTime = TimeSpan.FromSeconds(1.5);

    /// <summary>
    ///     Refused a turn for this long, ready to fire otherwise, the NPC counts as waiting for one: its HTN
    ///         (<c>AwaitingFireTurnPrecondition</c>) may take it to cover or a new spot rather than stand there.
    /// </summary>
    [DataField]
    public TimeSpan MoveAfter = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     No refusal for this long, and it is no longer waiting: it got a turn, or stopped asking for one.
    /// </summary>
    [DataField]
    public TimeSpan WaitMemory = TimeSpan.FromSeconds(0.5);
}
