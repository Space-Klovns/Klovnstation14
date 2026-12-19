namespace Content.Server._KS14.CrewVehicle.Intercom;

/// <summary>
///     On a crew vehicle's hull while its intercom is broadcasting the dash jukebox outside: the audio played from the
///         hull, and the jukebox stream it follows.
/// </summary>
/// <remarks>
///     Runtime state only, never saved, added and removed by <see cref="KsCrewVehicleIntercomMusicSystem"/>.
/// </remarks>
[RegisterComponent, UnsavedComponent, Access(typeof(KsCrewVehicleIntercomMusicSystem))]
public sealed partial class KsCrewVehicleIntercomMusicComponent : Component
{
    /// <summary>
    ///     The jukebox's own audio stream, inside, that <see cref="Stream"/> copies.
    /// </summary>
    [ViewVariables]
    public EntityUid? Source;

    /// <summary>
    ///     The audio playing from the hull.
    /// </summary>
    [ViewVariables]
    public EntityUid? Stream;
}
