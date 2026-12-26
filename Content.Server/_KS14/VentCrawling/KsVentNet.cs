using System.Numerics;
using Content.Server.NodeContainer.NodeGroups;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.VentCrawling;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// A <see cref="KsVentTopology"/> and the real pipes behind it, which stay on the server.
/// </summary>
public sealed class KsVentNet(BaseNodeGroup group, KsVentTopology topology, List<PipeNode[]> runs, List<(EntityUid Uid, int Vertex)> outlets)
{
    /// <summary>
    /// Once it is <see cref="BaseNodeGroup.Removed"/>, this no longer matches the pipes.
    /// </summary>
    public readonly BaseNodeGroup Group = group;
    public readonly KsVentTopology Topology = topology;

    /// <summary>
    /// The openings behind <see cref="KsVentMapComponent.Outlets"/>, in the same order.
    /// </summary>
    public readonly List<(EntityUid Uid, int Vertex)> Outlets = outlets;

    /// <summary>
    /// The pipe that a location is in, and where that pipe was when this was mapped.
    /// </summary>
    public PipeNode GetPipe(KsVentLocation location, out Vector2 pipePosition)
    {
        // The pipes of a run are evenly spaced.
        var run = runs[location.Edge];
        var length = Topology.Edges[location.Edge].Length;
        var index = length <= 0f ? 0 : (int)MathF.Round(location.Offset / length * (run.Length - 1));
        index = Math.Clamp(index, 0, run.Length - 1);
        var offset = run.Length <= 1 ? 0f : length * index / (run.Length - 1);
        pipePosition = Topology.GetPosition(location with { Offset = offset });
        return run[index];
    }

    /// <summary>
    /// The location nearest to a position on the grid, on the runs that a pipe is part of.
    /// </summary>
    public bool TryLocate(PipeNode pipe, Vector2 position, out KsVentLocation location)
    {
        location = default;
        var best = float.PositiveInfinity;
        for (var i = 0; i < runs.Count; i++)
        {
            if (Array.IndexOf(runs[i], pipe) < 0)
                continue;

            var edge = Topology.Edges[i];
            var from = Topology.GetPosition(edge.From);
            var direction = edge.Length <= 0f ? Vector2.Zero : (Topology.GetPosition(edge.To) - from) / edge.Length;
            var candidate = new KsVentLocation(i, Math.Clamp(Vector2.Dot(position - from, direction), 0f, edge.Length));
            var distance = (Topology.GetPosition(candidate) - position).LengthSquared();
            if (distance >= best)
                continue;

            best = distance;
            location = candidate;
        }

        return best < float.PositiveInfinity;
    }
}
