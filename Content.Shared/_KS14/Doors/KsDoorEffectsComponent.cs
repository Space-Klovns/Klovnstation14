namespace Content.Shared._KS14.Doors;

/// <summary>
///     A door whose overlay layers (lights, panel, weld, sparks) are drawn from a shared effects RSI. Which one
///     depends on the door's own RSI, see <see cref="KsDoorEffectsPrototype"/>.
/// </summary>
[RegisterComponent]
public sealed partial class KsDoorEffectsComponent : Component;
