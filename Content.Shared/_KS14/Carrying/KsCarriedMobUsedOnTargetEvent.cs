namespace Content.Shared._KS14.Carrying;

/// <summary>
///     Raised on the target of a use click made with a fireman-carried mob's virtual item, so a target can take the
///         carried mob instead of the virtual item swallowing the click.
/// </summary>
[ByRefEvent]
public record struct KsCarriedMobUsedOnTargetEvent(EntityUid Carried, EntityUid User)
{
    public bool Handled;
}
