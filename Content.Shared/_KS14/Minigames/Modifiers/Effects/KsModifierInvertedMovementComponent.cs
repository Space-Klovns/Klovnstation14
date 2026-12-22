using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     Inverts the body's movement input: pressing a direction walks the opposite way. Predicted, so the client moves
///         at once; the value is read by <see cref="Content.Shared._KS14.Movement.UpdateWishDirEvent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsModifierInvertedMovementComponent : Component;
