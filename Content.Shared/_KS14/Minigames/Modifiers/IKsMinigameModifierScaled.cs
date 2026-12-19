namespace Content.Shared._KS14.Minigames.Modifiers;

/// <summary>
///     A modifier effect component whose value the host's slider sets. Implemented over the component's own
///     <c>[DataField] Value</c> field, so <see cref="KsMinigameModifierSystem"/> can write the value before the
///     component is added without reaching past <c>[Access]</c>.
/// </summary>
public interface IKsMinigameModifierScaled
{
    float ModifierValue { get; set; }
}
