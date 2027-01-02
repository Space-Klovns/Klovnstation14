using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     Marks a map whose players each perceive it differently.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsHallucinationZoneComponent : Component;
