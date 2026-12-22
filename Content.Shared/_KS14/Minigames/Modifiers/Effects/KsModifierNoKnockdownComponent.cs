using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     The body cannot be stunned or knocked down. A toggle: the host's slider is absent, so its stored value is 1.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsModifierNoKnockdownComponent : Component;
