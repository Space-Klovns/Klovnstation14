namespace Content.Client._KS14.Accessories;

/// <summary>
///     On a jumpsuit holding accessories: the sprite layer keys <see cref="KsAccessoryVisualsSystem"/> added to draw them
///         on the uniform's own icon, so a redraw can take them off again.
/// </summary>
[RegisterComponent]
[Access(typeof(KsAccessoryVisualsSystem))]
public sealed partial class KsAccessoryIconLayersComponent : Component
{
    [ViewVariables]
    public List<string> LayerKeys = new();
}
