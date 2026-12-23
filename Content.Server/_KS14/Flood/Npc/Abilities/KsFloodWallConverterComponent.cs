namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// A form that, when autonomous, converts station walls and windows, and remembers those it could not get to.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodWallConversionSystem))]
public sealed partial class KsFloodWallConverterComponent : Component
{
    /// <summary>
    /// How long it ignores a wall it could not get to or work on. Short, as a path can also fail only for a moment.
    /// </summary>
    [DataField]
    public TimeSpan IgnoreDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Walls it could not get to or work on, and when it may try each again.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> IgnoredWalls = new();
}
