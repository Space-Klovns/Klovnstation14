namespace Content.Shared._KS14.FieldGenerator;

/// <summary>
///     On a grid that has had field generators anchored to it: where they are, for finding the ones that face each other.
///         Server-side only: anchoring is not tracked on the client.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsFieldGeneratorSystem))]
public sealed partial class KsFieldGeneratorGridComponent : Component
{
    /// <summary>
    ///     The anchored generators on each tile that has any.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, HashSet<EntityUid>> Generators = [];
}
