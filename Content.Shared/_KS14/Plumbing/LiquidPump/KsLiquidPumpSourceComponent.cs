namespace Content.Shared._KS14.Plumbing.LiquidPump;

/// <summary>
///     Marks an entity as a liquid source a liquid pump can draw from.
/// </summary>
[RegisterComponent]
public sealed partial class KsLiquidPumpSourceComponent : Component
{
    /// <summary>
    ///     The solution on the source the pump draws from.
    /// </summary>
    [DataField]
    public string SolutionName = "solution";
}
