using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server.NodeContainer.NodeGroups;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.VentCrawling;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Turns a pipe network into the small graph that its crawlers are sent.
/// </summary>
public sealed partial class KsVentTopologySystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<KsVentOpeningComponent> _openingQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    /// More than any real network has. The whole graph goes to the player in one piece.
    /// </summary>
    public const int MaxVertices = 4096;

    /// <summary>
    /// Maps the pipes that can be reached from one of them without leaving its grid.
    /// </summary>
    public bool TryBuild(PipeNode start, [NotNullWhen(true)] out KsVentNet? net)
    {
        net = null;
        if (start.Deleting || start.NodeGroup is not BaseNodeGroup { Remaking: false, Removed: false } group ||
            !TryComp(start.Owner, out TransformComponent? startTransform) || !startTransform.Anchored ||
            startTransform.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        var pipes = Collect(start, (gridUid, gridComponent));
        var vertices = pipes.Keys.Where(pipe => IsVertex(pipe, pipes)).ToList();
        if (vertices.Count > MaxVertices)
        {
            Log.Warning($"The pipe network of {ToPrettyString(start.Owner)} has {vertices.Count} vertices, too many to crawl through.");
            return false;
        }

        var indices = new Dictionary<PipeNode, int>();
        foreach (var vertex in vertices)
            indices.Add(vertex, indices.Count);

        var edges = new List<KsVentEdge>();
        var runs = new List<PipeNode[]>();
        foreach (var vertex in vertices)
        {
            foreach (var neighbour in pipes[vertex].Neighbours)
            {
                var run = FollowRun(vertex, neighbour, pipes, indices);
                var end = run[^1];
                // Every run is found from both of its ends.
                if (indices[end] <= indices[vertex])
                    continue;

                var length = ((Vector2)(pipes[end].Tile - pipes[vertex].Tile)).Length();
                edges.Add(new KsVentEdge(indices[vertex], indices[end], length));
                runs.Add(run.ToArray());
            }
        }

        if (edges.Count == 0)
        {
            edges.Add(new KsVentEdge(0, 0, 0f));
            runs.Add([vertices[0]]);
        }

        var topology = new KsVentTopology
        {
            Vertices = vertices.Select(vertex => pipes[vertex].Tile).ToArray(),
            Edges = edges.ToArray(),
        };
        var outlets = vertices.Where(IsOpening).Select(vertex => (vertex.Owner, indices[vertex])).ToList();
        net = new KsVentNet(group, topology, runs, outlets);
        return true;
    }

    private readonly record struct Pipe(Vector2i Tile, List<PipeNode> Neighbours);

    // What each node reaches is taken from the network, as valves and manifolds are not joined by their tiles.
    private Dictionary<PipeNode, Pipe> Collect(PipeNode start, Entity<MapGridComponent> grid)
    {
        var pipes = new Dictionary<PipeNode, Pipe>();
        var queue = new Queue<PipeNode>();

        void Add(PipeNode node)
        {
            pipes.Add(node, new Pipe(_mapSystem.TileIndicesFor(grid, grid.Comp, Transform(node.Owner).Coordinates), new List<PipeNode>()));
            queue.Enqueue(node);
        }

        Add(start);
        while (queue.TryDequeue(out var node))
        {
            foreach (var reachable in node.ReachableNodes)
            {
                if (reachable is not PipeNode { Deleting: false } other || other == node ||
                    other.NodeGroup != start.NodeGroup || Transform(other.Owner).GridUid != grid.Owner)
                    continue;

                if (!pipes.ContainsKey(other))
                    Add(other);

                pipes[node].Neighbours.Add(other);
            }
        }

        return pipes;
    }

    private bool IsOpening(PipeNode node)
        => _openingQuery.TryComp(node.Owner, out var openingComponent) && openingComponent.Node == node.Name;

    // Anything but the middle of a straight run.
    private bool IsVertex(PipeNode node, Dictionary<PipeNode, Pipe> pipes)
    {
        var (tile, neighbours) = pipes[node];
        if (IsOpening(node) || neighbours.Count != 2)
            return true;

        var first = pipes[neighbours[0]].Tile - tile;
        var second = pipes[neighbours[1]].Tile - tile;
        return first != -second || Math.Abs(first.X) + Math.Abs(first.Y) != 1;
    }

    private static List<PipeNode> FollowRun(
        PipeNode vertex,
        PipeNode next,
        Dictionary<PipeNode, Pipe> pipes,
        Dictionary<PipeNode, int> vertices)
    {
        var run = new List<PipeNode> { vertex, next };
        while (!vertices.ContainsKey(run[^1]))
        {
            var neighbours = pipes[run[^1]].Neighbours;
            run.Add(neighbours[0] == run[^2] ? neighbours[1] : neighbours[0]);
        }

        return run;
    }
}
