namespace Content.Client._KS14.Anchorless.Systems;

/// <summary>
///     While an entity shows its horror form: which of its own sprite layers were visible, to put them back.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(AnchorlessHorrorVisualSystem))]
public sealed partial class AnchorlessHorrorHiddenLayersComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public List<bool> Visible = new();
}
