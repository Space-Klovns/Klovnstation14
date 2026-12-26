using Robust.Shared.GameStates;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// The end of a pipe that a <see cref="KsVentCrawlerComponent"/> can climb in and out of.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsVentOpeningComponent : Component
{
    /// <summary>
    /// The pipe node behind the opening.
    /// </summary>
    [DataField]
    public string Node = "pipe";
}
