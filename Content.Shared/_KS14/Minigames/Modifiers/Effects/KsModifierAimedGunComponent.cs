using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     On a gun held by a body with <see cref="KsModifierAimComponent"/>: the spread multiplier copied from that body.
///         Added by the server when the gun is held, so the client's predicted spread agrees.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsModifierAimSystem))]
public sealed partial class KsModifierAimedGunComponent : Component, IKsMinigameModifierScaled
{
    [DataField, AutoNetworkedField]
    public float Value = 1f;

    float IKsMinigameModifierScaled.ModifierValue { get => Value; set => Value = value; }
}
