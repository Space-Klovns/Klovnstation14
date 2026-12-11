namespace Content.Shared._KS14.WallHealer;

/// <summary>
///     Marks a wall healer the server has to watch: a hand is in, or its pools are recharging and it should chime once
///         they are full. Only the server adds it, so <see cref="KsWallHealerSystem"/>'s update skips every idle station.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsWallHealerSystem))]
public sealed partial class KsActiveWallHealerComponent : Component
{
    /// <summary>
    ///     When every pool will be full, if they are recharging.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan? RechargedAt;
}
