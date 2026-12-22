using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     Multiplies the body's movement speed: <see cref="Value"/> scales both the walk and sprint speeds. A shared,
///     predicted component so the client's own movement agrees with the server's.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsModifierBodySystem))]
public sealed partial class KsModifierSpeedComponent : Component, IKsMinigameModifierScaled
{
    [DataField, AutoNetworkedField]
    public float Value = 1f;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}
