namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Marks where people taken out of a raid are put: by an extraction point, or when the raid map is cleared away.
///         One is picked at random from those not on a raid map.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidReturnPointComponent : Component;
