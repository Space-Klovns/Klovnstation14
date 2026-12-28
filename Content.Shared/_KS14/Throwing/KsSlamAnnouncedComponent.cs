namespace Content.Shared._KS14.Throwing;

/// <summary>
///     Client only: when this thrown entity's predicted slam was last announced. Not networked, so that resetting the
///         prediction leaves it be.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsThrownSlamSystem))]
public sealed partial class KsSlamAnnouncedComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan? AnnouncedAt;
}
