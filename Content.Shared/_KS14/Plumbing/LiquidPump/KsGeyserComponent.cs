namespace Content.Shared._KS14.Plumbing.LiquidPump;

/// <summary>
///     Marks a geyser entity as a source a liquid pump can draw from.
/// </summary>
[RegisterComponent]
public sealed partial class KsGeyserComponent : Component
{
    /// <summary>
    ///     The solution on the geyser the pump draws from.
    /// </summary>
    [DataField]
    public string SolutionName = "solution";
}
