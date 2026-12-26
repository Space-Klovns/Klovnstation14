using Robust.Shared.GameStates;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// Carries someone through the pipes. It is on <see cref="Content.Shared.Eye.VisibilityFlags.KsVents"/>, and so is
/// whoever is inside.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsVentHolderComponent : Component
{
    public const string ContainerId = "ks-vent-holder";
}
