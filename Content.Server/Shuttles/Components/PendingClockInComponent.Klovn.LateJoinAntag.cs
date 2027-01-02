namespace Content.Server.Shuttles.Components;

public sealed partial class PendingClockInComponent
{
    /// <summary>
    ///     Whether using up the coupon may make its holder a late-join antag. Not for someone who was already in the
    ///         round.
    /// </summary>
    [DataField]
    public bool KsRollsLateJoinAntag = true;
}
