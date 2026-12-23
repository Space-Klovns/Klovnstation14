namespace Content.Client.Chemistry.Visualizers;

public sealed partial class SmokeVisualizerSystem
{
    /// <summary>
    /// The smoke's sprite colour, from its reagents' colour and the overrides on its component.
    /// </summary>
    private static Color KsGetSmokeColor(SmokeVisualsComponent component, Color reagentColor)
    {
        if (component.KsColor is { } color)
            return color.WithAlpha(color.A * (component.KsAlpha ?? 1f));

        return reagentColor.WithAlpha(component.KsAlpha ?? reagentColor.A);
    }
}
