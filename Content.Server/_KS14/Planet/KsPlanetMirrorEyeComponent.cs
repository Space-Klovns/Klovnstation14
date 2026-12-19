namespace Content.Server._KS14.Planet;

/// <summary>
///     An eye past an edge of a wrapping planet, kept for a player near that edge so that PVS sends them what lies
///         across the seam. Lives outside the planet's bounds on purpose, so it is never put back like a stray.
/// </summary>
[RegisterComponent]
public sealed partial class KsPlanetMirrorEyeComponent : Component;
