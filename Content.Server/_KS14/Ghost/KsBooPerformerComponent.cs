namespace Content.Server._KS14.Ghost;

/// <summary>
///     Lets something that isn't a ghost use the ghosts' boo action, spooking what is around it.
/// </summary>
[RegisterComponent, Access(typeof(KsBooPerformerSystem))]
public sealed partial class KsBooPerformerComponent : Component
{
    /// <summary>
    ///     How far the boo reaches, in tiles.
    /// </summary>
    [DataField]
    public float BooRadius = 3f;

    /// <summary>
    ///     The most entities one boo spooks.
    /// </summary>
    [DataField]
    public int BooMaxTargets = 3;
}
