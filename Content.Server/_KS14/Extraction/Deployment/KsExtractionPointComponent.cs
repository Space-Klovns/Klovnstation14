namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Stands on a raid map and takes whoever holds on to it for <see cref="ExtractDelay"/> back to a return point,
///         while the raid is open.
/// </summary>
[RegisterComponent, Access(typeof(KsExtractionPointSystem))]
public sealed partial class KsExtractionPointComponent : Component
{
    [DataField]
    public TimeSpan ExtractDelay = TimeSpan.FromSeconds(8);
}
