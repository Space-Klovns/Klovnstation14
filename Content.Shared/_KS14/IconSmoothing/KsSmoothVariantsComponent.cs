namespace Content.Shared._KS14.IconSmoothing;

/// <summary>
/// Gives an icon-smoothing entity one of several interchangeable sets of smoothing states, picked by the client from
/// the tile it is anchored to. So every client agrees without anything being sent. The sets must join each other.
/// </summary>
[RegisterComponent]
public sealed partial class KsSmoothVariantsComponent : Component
{
    /// <summary>
    /// The state bases to pick from, each used as <c>IconSmooth</c>'s <c>base</c>.
    /// </summary>
    [DataField(required: true)]
    public List<string> Bases = new();
}
