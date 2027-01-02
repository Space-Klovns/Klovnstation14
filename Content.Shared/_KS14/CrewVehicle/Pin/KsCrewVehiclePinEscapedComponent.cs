namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     On a person who has broken free of crew vehicles and is still under them: those hulls don't pin them again until
///         they have crawled out from under.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, UnsavedComponent, Access(typeof(KsCrewVehiclePinEscapeSystem))]
public sealed partial class KsCrewVehiclePinEscapedComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public HashSet<EntityUid> Hulls = new();

    /// <summary>
    ///     Until when they can't be pinned against something again, having broken free of that.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan WallUntil;
}
