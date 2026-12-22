using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     The body is weightless. Predicted, so the client's own movement agrees with the server's. Magboots also write
///     <c>Handled</c> on <c>IsWeightlessEvent</c> (order undefined); deathmatch loadouts carry none, so the two never meet.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsModifierWeightlessComponent : Component;
