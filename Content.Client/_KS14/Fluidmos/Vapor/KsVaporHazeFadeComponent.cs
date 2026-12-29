namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     On a grid with <see cref="Content.Shared._KS14.Fluidmos.Vapor.KsVaporHazeComponent"/>: its haze as it is on screen.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsVaporHazeSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsVaporHazeFadeComponent : Component
{
    /// <summary>
    ///     By chunk. One that was taken away stays until it has faded.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, KsVaporHazeFade> Chunks = new();
}
