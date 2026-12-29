using Robust.Shared.Timing;

namespace Content.Server._KS14.Atmos.HazeEdges;

/// <summary>
///     On a grid with air: what <see cref="KsHazeEdgeSystem"/> has to know to keep up with it.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsHazeEdgeSystem))]
public sealed partial class KsHazeEdgeUpkeepComponent : Component
{
    /// <summary>
    ///     Chunks with gas that is seen, as of <see cref="LookedAt"/>.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> GasChunks = new();

    [ViewVariables]
    public GameTick LookedAt;

    /// <summary>
    ///     Chunks of <see cref="Content.Shared._KS14.Atmos.HazeEdges.KsHazeEdgesComponent"/> where something airtight changed since.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> Stale = new();
}
