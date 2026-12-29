namespace Content.Server._KS14.Planet.Seams;

/// <summary>
///     What stands along the edges of a wrapping planet's streamed chunks.
/// </summary>
/// <remarks>
///     Not saved, as nothing of a planet is: see <see cref="KsPlanetDataComponent"/>.
/// </remarks>
[RegisterComponent, Access(typeof(KsPlanetSeamSystem))]
public sealed partial class KsPlanetSeamsComponent : Component
{
    /// <summary>
    ///     The doorway pairs along streamed edge chunks, by edge (0 south and north, 1 west and east) and column or row.
    /// </summary>
    public readonly Dictionary<Vector2i, (EntityUid A, EntityUid B)> Seams = new();

    /// <summary>
    ///     Stand-ins past the opposite edges for solid things near an edge, by the thing they stand in for.
    /// </summary>
    public readonly Dictionary<EntityUid, List<EntityUid>> Proxies = new();
}
