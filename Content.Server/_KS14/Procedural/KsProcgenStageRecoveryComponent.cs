namespace Content.Server._KS14.Procedural;

/// <summary>
/// Server-only recovery identity on the captured map. This never grants active scene ownership,
/// initialization, validation or publication authority; those still require the session component.
/// </summary>
[RegisterComponent]
public sealed partial class KsProcgenStageRecoveryComponent : Component
{
    public KsProcgenStageHandle? Stage { get; internal set; }
}
