using Content.Shared._KS14.Atmos.HazeEdges;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Fluidmos.Vapor;

/// <summary>
///     On a grid with vapor thick enough to see in its air: what it looks like. On a client, only the chunks near its player.
/// </summary>
/// <remarks>
///     Players get chunks through <see cref="KsVaporHazeUpdateEvent"/>, since a component's state would go to everyone who
///         sees any of the grid. The state is for replays.
/// </remarks>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class KsVaporHazeComponent : Component
{
    /// <summary>
    ///     By <see cref="KsVaporHazeChunk.Index"/>. A chunk without any haze is taken out.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, KsVaporHazeChunk> Chunks = new();
}

/// <summary>
///     What changed in the haze around one player.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVaporHazeUpdateEvent : EntityEventArgs
{
    /// <summary>
    ///     By grid.
    /// </summary>
    public Dictionary<NetEntity, List<KsVaporHazeChunk>> Updated = new();

    /// <summary>
    ///     By grid, chunks that cleared up or went out of range.
    /// </summary>
    public Dictionary<NetEntity, List<Vector2i>> Removed = new();

    /// <summary>
    ///     By grid, what stops haze there. In the same message so that no haze is seen without it.
    /// </summary>
    public Dictionary<NetEntity, List<KsHazeEdgeChunk>> Edges = new();
}

[Serializable, NetSerializable]
public sealed class KsVaporHazeState(Dictionary<Vector2i, KsVaporHazeChunk> chunks) : ComponentState
{
    public readonly Dictionary<Vector2i, KsVaporHazeChunk> Chunks = chunks;
}

[Serializable, NetSerializable]
public sealed class KsVaporHazeDeltaState(Dictionary<Vector2i, KsVaporHazeChunk> modified, HashSet<Vector2i> all)
    : ComponentState, IComponentDeltaState<KsVaporHazeState>
{
    public readonly Dictionary<Vector2i, KsVaporHazeChunk> Modified = modified;

    /// <summary>
    ///     Every chunk there is, so that the others can go.
    /// </summary>
    public readonly HashSet<Vector2i> All = all;

    public void ApplyToFullState(KsVaporHazeState state)
    {
        ApplyTo(state.Chunks);
    }

    public KsVaporHazeState CreateNewFullState(KsVaporHazeState state)
    {
        var chunks = new Dictionary<Vector2i, KsVaporHazeChunk>(state.Chunks);
        ApplyTo(chunks);
        return new KsVaporHazeState(chunks);
    }

    public void ApplyTo(Dictionary<Vector2i, KsVaporHazeChunk> chunks)
    {
        foreach (var index in chunks.Keys)
        {
            if (!All.Contains(index))
                chunks.Remove(index);
        }

        foreach (var (index, chunk) in Modified)
        {
            chunks[index] = chunk;
        }
    }
}
