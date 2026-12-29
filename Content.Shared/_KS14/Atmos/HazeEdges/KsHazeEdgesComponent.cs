using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Atmos.HazeEdges;

/// <summary>
///     On a grid with haze, of vapor or of visible gas: what stops it around where it is. On a client, only near its player.
/// </summary>
/// <remarks>
///     Players get chunks through <see cref="KsVaporHazeUpdateEvent"/>. The state is for replays.
/// </remarks>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class KsHazeEdgesComponent : Component
{
    /// <summary>
    ///     By <see cref="KsHazeEdgeChunk.Index"/>.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, KsHazeEdgeChunk> Chunks = new();
}

[Serializable, NetSerializable]
public sealed class KsHazeEdgesState(Dictionary<Vector2i, KsHazeEdgeChunk> chunks) : ComponentState
{
    public readonly Dictionary<Vector2i, KsHazeEdgeChunk> Chunks = chunks;
}
