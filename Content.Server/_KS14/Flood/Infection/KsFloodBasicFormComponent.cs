namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Marks the combat forms that hosts turn into, as opposed to what those evolve into. Only they can evolve into a
/// stronger combat form, and they are reanimated as what they were.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloodBasicFormComponent : Component;
