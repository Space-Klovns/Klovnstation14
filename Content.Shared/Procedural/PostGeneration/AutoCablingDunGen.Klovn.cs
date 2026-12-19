namespace Content.Shared.Procedural.PostGeneration;

// KS14: the fork's data on the upstream layer.
public sealed partial class AutoCablingDunGen
{
    /// <summary>
    ///     Makes each step of cable cost a little more the nearer a wall it is, so a run in a corridor three or more
    ///         wide keeps to the middle. Off by default: a stock config lays what it always did.
    /// </summary>
    [DataField]
    public bool KsCentreCorridors;
}
