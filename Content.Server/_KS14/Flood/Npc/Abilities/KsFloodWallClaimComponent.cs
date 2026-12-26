namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// A wall a constructor is converting, so that others leave it alone.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodWallConversionSystem))]
public sealed partial class KsFloodWallClaimComponent : Component
{
    /// <summary>
    /// The constructor at work on it.
    /// </summary>
    [ViewVariables]
    public EntityUid Builder;
}
