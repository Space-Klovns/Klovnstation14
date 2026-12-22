namespace Content.Client.Chemistry.Visualizers;

/// <summary>
/// A component that changes color to match its contained reagents.
/// Managed by <see cref="SmokeVisualizerSystem"/>.
/// Only functions with smoke at the moment.
/// </summary>
[RegisterComponent]
[Access(typeof(SmokeVisualizerSystem))]
public sealed partial class SmokeVisualsComponent : Component
{
    // KS14 start
    /// <summary>
    /// If set, the smoke's alpha, whatever its reagents' colour; the smoke machine's smoke is faint.
    /// </summary>
    [DataField]
    public float? KsAlpha;

    /// <summary>
    /// If set, a cosmetic smoke colour independent of its reagent composition.
    /// </summary>
    [DataField]
    public Color? KsColor;
    // KS14 end
}
