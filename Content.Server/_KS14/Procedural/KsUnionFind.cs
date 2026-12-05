namespace Content.Server._KS14.Procedural;

/// <summary>
///     Disjoint sets over the nodes <c>0 .. count - 1</c>, each starting alone. The lower index stays the root of a
///         union, so which node a set is found by never depends on the order of unions.
/// </summary>
public sealed class KsUnionFind
{
    private readonly int[] _parent;

    public KsUnionFind(int count)
    {
        _parent = new int[count];

        for (var i = 0; i < count; i++)
        {
            _parent[i] = i;
        }
    }

    /// <summary>
    ///     The root of the set holding <paramref name="node"/>.
    /// </summary>
    public int Find(int node)
    {
        while (_parent[node] != node)
        {
            _parent[node] = _parent[_parent[node]];
            node = _parent[node];
        }

        return node;
    }

    /// <summary>
    ///     Joins the sets holding the two nodes.
    /// </summary>
    public void Union(int nodeA, int nodeB)
    {
        var rootA = Find(nodeA);
        var rootB = Find(nodeB);

        if (rootA == rootB)
            return;

        if (rootA < rootB)
            _parent[rootB] = rootA;
        else
            _parent[rootA] = rootB;
    }
}
