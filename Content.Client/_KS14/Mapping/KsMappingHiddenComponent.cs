namespace Content.Client._KS14.Mapping;

/// <summary>Marks an entity hidden by the mapping editor's visibility controls.</summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsMappingVisibilityUIController))]
public sealed partial class KsMappingHiddenComponent : Component
{
    /// <summary>
    ///     Whether its sprite was visible before the controls hid it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool WasVisible;
}
