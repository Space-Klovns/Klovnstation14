namespace Content.Shared._KS14.CrewVehicle.Pin;

/// <summary>
///     On a person who has broken free of crew vehicles and is still under them: those hulls don't pin them again until
///         they have crawled out from under.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsCrewVehiclePinSystem))]
public sealed partial class KsCrewVehiclePinEscapedComponent : Component
{
    [ViewVariables]
    public HashSet<EntityUid> Hulls = new();
}
