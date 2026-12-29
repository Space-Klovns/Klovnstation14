using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.GameStates;

namespace Content.Client._KS14.Atmos.HazeEdges;

/// <summary>
///     Keeps what the server sends about where haze stops.
/// </summary>
public sealed partial class KsHazeEdgeSystem : EntitySystem
{
    [Dependency] private EntityQuery<KsHazeEdgesComponent> _edgesQuery = default!;

    [SubscribeNetworkEvent]
    private void OnUpdate(KsVaporHazeUpdateEvent args)
    {
        foreach (var (gridNetEntity, updated) in args.Edges)
        {
            if (!TryGetEntity(gridNetEntity, out var gridUid) || !_edgesQuery.TryComp(gridUid, out var edgesComponent))
                continue;

            foreach (var chunk in updated)
            {
                edgesComponent.Chunks[chunk.Index] = chunk;
            }
        }
    }

    /// <summary>
    ///     Watching a replay, which has states instead of the messages.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHandleState(Entity<KsHazeEdgesComponent> entity, ref ComponentHandleState args)
    {
        if (args.Current is KsHazeEdgesState state)
            entity.Comp.Chunks = new(state.Chunks);
    }
}
