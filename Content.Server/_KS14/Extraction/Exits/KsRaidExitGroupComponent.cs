namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     On an extraction point that is one of several making up a single exit, such as the pods of an exit room: whoever
///         counts exits counts them once, usable while any of them is. A point without it is an exit by itself. Made and
///         written by <see cref="KsRaidExitGroupSystem"/>.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsRaidExitGroupSystem))]
public sealed partial class KsRaidExitGroupComponent : Component
{
    /// <summary>
    ///     The point the exit goes by, for its name and its place. The same for every point of the exit, itself included.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid MainUid;
}
