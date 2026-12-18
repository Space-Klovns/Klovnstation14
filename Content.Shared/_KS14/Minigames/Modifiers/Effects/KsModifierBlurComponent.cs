using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     Adds <see cref="Value"/> to the body's blur, clamped by <c>BlurryVisionComponent.MaxMagnitude</c>. Predicted so the
///         client's own view agrees with the server's.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsModifierBodySystem))]
public sealed partial class KsModifierBlurComponent : Component, IKsMinigameModifierScaled
{
    [DataField, AutoNetworkedField]
    public float Value;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}
