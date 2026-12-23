namespace Content.Client.Chemistry.Visualizers;

/// <summary>
/// Fork overrides of the smoke's colour. <see cref="SmokeVisualizerSystem"/> combines them.
/// </summary>
public sealed partial class SmokeVisualsComponent
{
    /// <summary>
    /// If set, how opaque the smoke is, whatever its reagents' alpha; the smoke machine's smoke is faint.
    /// With <see cref="KsColor"/> also set, the two alphas are multiplied.
    /// </summary>
    [DataField]
    public float? KsAlpha;

    /// <summary>
    /// If set, a cosmetic smoke colour that replaces the reagents' colour, alpha included.
    /// Its alpha is always used: alone it is the smoke's alpha (opaque for an RGB hex code), and
    /// <see cref="KsAlpha"/> scales it rather than overwriting it.
    /// </summary>
    [DataField]
    public Color? KsColor;
}
