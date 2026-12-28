namespace Content.Server._KS14.Planet.Seams;

/// <summary>
///     An eye past an edge of a wrapping planet, kept for a player near that edge so that PVS sends them what lies
///         across the seam. Lives outside the planet's bounds on purpose, so it is never put back like a stray.
/// </summary>
[RegisterComponent, Access(typeof(KsPlanetMirrorEyeSystem))]
public sealed partial class KsPlanetMirrorEyeComponent : Component
{
    /// <summary>
    ///     Whether the player it is for streams terrain in, and so this does too: not a plain ghost.
    /// </summary>
    [ViewVariables]
    public bool LoadsTerrain;
}
