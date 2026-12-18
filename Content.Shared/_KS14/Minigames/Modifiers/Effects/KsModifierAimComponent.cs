using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     On the body: <see cref="Value"/> scales the spread of every gun the body holds. Read by <see cref="KsModifierAimSystem"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsModifierAimSystem))]
public sealed partial class KsModifierAimComponent : Component, IKsMinigameModifierScaled
{
    [DataField, AutoNetworkedField]
    public float Value = 1f;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}
