namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     A pad that sends whoever stands on it into the open raid, after <see cref="DeployDelay"/>. It says when a raid
///         opens, closes and is cleared away.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidDeployPadSystem))]
public sealed partial class KsRaidDeployPadComponent : Component
{
    [DataField]
    public TimeSpan DeployDelay = TimeSpan.FromSeconds(3);
}
