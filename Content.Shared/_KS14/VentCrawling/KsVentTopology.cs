using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// A straight run of pipe between two vertices of a <see cref="KsVentTopology"/>.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct KsVentEdge(int From, int To, float Length);

/// <summary>
/// A place in a <see cref="KsVentTopology"/>: so many tiles along an edge, counted from <see cref="KsVentEdge.From"/>.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct KsVentLocation(int Edge, float Offset);

/// <summary>
/// An opening that can be travelled to. A shut one can be reached, but not left through.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct KsVentOutlet(int Vertex, bool Open);

/// <summary>
/// The bends, junctions and ends of a pipe network, and the straight runs between them. Never changed once made.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsVentTopology
{
    /// <summary>
    /// The tile of each vertex.
    /// </summary>
    public Vector2i[] Vertices = [];

    /// <summary>
    /// There is always at least one: a pipe on its own has an edge of no length from its vertex to itself.
    /// </summary>
    public KsVentEdge[] Edges = [];

    [NonSerialized]
    private List<int>[]? _edgesOfVertex;

    public Vector2 GetPosition(int vertex)
        => (Vector2)Vertices[vertex] + new Vector2(0.5f, 0.5f);

    /// <summary>
    /// Where a location is on the grid.
    /// </summary>
    public Vector2 GetPosition(KsVentLocation location)
    {
        var edge = Edges[location.Edge];
        return edge.Length <= 0f
            ? GetPosition(edge.From)
            : Vector2.Lerp(GetPosition(edge.From), GetPosition(edge.To), location.Offset / edge.Length);
    }

    public bool IsAt(KsVentLocation location, int vertex)
    {
        var edge = Edges[location.Edge];
        return edge.From == vertex && location.Offset <= 0f || edge.To == vertex && location.Offset >= edge.Length;
    }

    /// <summary>
    /// Where a route has led after so many tiles, and whether that is its end.
    /// </summary>
    public KsVentLocation Follow(KsVentLocation origin, List<int> path, float distance, out bool arrived)
    {
        arrived = false;
        var location = origin;
        for (var i = 0; i < path.Count; i++)
        {
            var vertex = path[i];
            var edge = Edges[location.Edge];
            var forward = edge.To == vertex;
            var length = forward ? edge.Length - location.Offset : location.Offset;
            if (distance < length)
                return location with { Offset = location.Offset + (forward ? distance : -distance) };

            distance -= length;
            location = location with { Offset = forward ? edge.Length : 0f };

            // The next leg starts from this vertex, on another edge.
            if (i + 1 < path.Count && TryGetEdge(vertex, path[i + 1], out var nextEdge))
                location = new KsVentLocation(nextEdge, Edges[nextEdge].From == vertex ? 0f : Edges[nextEdge].Length);
        }

        arrived = true;
        return location;
    }

    /// <summary>
    /// The shortest route from a location to a vertex. Ties go to the lowest vertex, so that the client and the
    /// server always agree.
    /// </summary>
    public bool TryFindPath(KsVentLocation origin, int target, List<int> path)
    {
        path.Clear();
        var distances = new float[Vertices.Length];
        var previous = new int[Vertices.Length];
        Array.Fill(distances, float.PositiveInfinity);
        Array.Fill(previous, -1);

        // TODO SANDBOX: a PriorityQueue, which content may not use.
        var queue = new SortedSet<(float Distance, int Vertex)>();
        void Reach(int vertex, int from, float distance)
        {
            if (distance > distances[vertex] || distance == distances[vertex] && from >= previous[vertex])
                return;

            distances[vertex] = distance;
            previous[vertex] = from;
            queue.Add((distance, vertex));
        }

        var start = Edges[origin.Edge];
        Reach(start.From, -1, origin.Offset);
        Reach(start.To, -1, start.Length - origin.Offset);

        var done = new bool[Vertices.Length];
        while (queue.Count > 0)
        {
            var next = queue.Min;
            queue.Remove(next);
            var vertex = next.Vertex;
            if (done[vertex])
                continue;

            done[vertex] = true;
            if (vertex == target)
                break;

            foreach (var index in GetEdgesOfVertex(vertex))
            {
                var edge = Edges[index];
                var other = edge.From == vertex ? edge.To : edge.From;
                if (!done[other])
                    Reach(other, vertex, distances[vertex] + edge.Length);
            }
        }

        if (!done[target])
            return false;

        for (var vertex = target; vertex != -1; vertex = previous[vertex])
            path.Add(vertex);

        path.Reverse();
        return true;
    }

    // The shortest one, as the search uses.
    private bool TryGetEdge(int from, int to, out int result)
    {
        result = -1;
        foreach (var index in GetEdgesOfVertex(from))
        {
            var edge = Edges[index];
            if ((edge.From == to || edge.To == to) && (result < 0 || edge.Length < Edges[result].Length))
                result = index;
        }

        return result >= 0;
    }

    private List<int> GetEdgesOfVertex(int vertex)
    {
        if (_edgesOfVertex == null)
        {
            _edgesOfVertex = new List<int>[Vertices.Length];
            for (var i = 0; i < _edgesOfVertex.Length; i++)
                _edgesOfVertex[i] = new List<int>();

            for (var i = 0; i < Edges.Length; i++)
            {
                _edgesOfVertex[Edges[i].From].Add(i);
                if (Edges[i].To != Edges[i].From)
                    _edgesOfVertex[Edges[i].To].Add(i);
            }
        }

        return _edgesOfVertex[vertex];
    }
}
