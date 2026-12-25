namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Someone in the pipes whose player has left, so that they make for the nearest way out.
/// </summary>
[RegisterComponent]
[Access(typeof(KsVentUnattendedSystem))]
public sealed partial class KsVentUnattendedComponent : Component;
