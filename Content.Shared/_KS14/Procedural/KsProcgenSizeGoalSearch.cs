using System.Collections;
using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// One operation's ordered, lazily extended candidate portfolio. Count/indexing expose already
/// materialized candidates; Candidates explicitly spends current work to request later strategies.
/// Captured inputs and cached complete layouts remain private to this search, with no global state.
/// </summary>
internal sealed class KsProcgenSizeGoalSearch : IReadOnlyList<KsProcgenSizeGoalLayout>
{
    private readonly IReadOnlyList<KsProcgenSizeGoalLayout> _initial;
    private readonly string? _networkId;
    private readonly IReadOnlyList<Vector2i> _cells = [];
    private readonly IReadOnlyList<KsProcgenRoomSizeGoal> _goals = [];
    private readonly int _minimumRoomCells;
    private readonly List<KsProcgenSizeGoalLayout> _connected = new();
    private KsProcgenConnectedSizeGoalSubdivision.Cursor? _connectedCursor;
    private bool _connectedReady;
    internal bool ConnectedSearchTruncated { get; private set; }

    internal KsProcgenSizeGoalSearch(IReadOnlyList<KsProcgenSizeGoalLayout> initial)
    { _initial = KsProcgenReadOnly.Copy(initial); _connectedReady = true; }

    internal KsProcgenSizeGoalSearch(IReadOnlyList<KsProcgenSizeGoalLayout> initial, string networkId,
        IReadOnlyList<Vector2i> cells, IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells)
    {
        _initial = KsProcgenReadOnly.Copy(initial); _networkId = networkId; _minimumRoomCells = minimumRoomCells;
        _cells = KsProcgenReadOnly.Copy(cells);
        _goals = goals.Select(goal => new KsProcgenRoomSizeGoal
        { Id = goal.Id, MinCells = goal.MinCells, MaxCells = goal.MaxCells, TargetCount = goal.TargetCount }).ToReadOnlyList();
    }

    public int Count => _initial.Count + _connected.Count;
    public KsProcgenSizeGoalLayout this[int index] => index < _initial.Count ? _initial[index] : _connected[index - _initial.Count];

    internal bool MayHaveCandidateAfter(int ordinal) => ordinal + 1 < Count || !_connectedReady;

    internal bool TryGetFirst(KsProcgenPartitionWorkBudget? work, out KsProcgenSizeGoalLayout? layout)
    {
        layout = null;
        if (work != null && !work.CheckActive()) return false;
        if (Count == 0 && work != null) AdvanceConnected(work);
        layout = Count == 0 ? null : this[0];
        return layout != null;
    }

    internal IEnumerable<KsProcgenSizeGoalLayout> Candidates(KsProcgenPartitionWorkBudget work)
    {
        foreach (var layout in _initial)
        {
            if (!work.CheckActive()) yield break;
            yield return layout;
        }
        var index = 0;
        while (true)
        {
            if (!work.CheckActive()) yield break;
            if (index < _connected.Count) { yield return _connected[index++]; continue; }
            if (!AdvanceConnected(work)) yield break;
        }
    }

    private bool AdvanceConnected(KsProcgenPartitionWorkBudget work)
    {
        if (_connectedReady) return false;
        if (_networkId == null || !work.CheckActive())
        {
            _connectedReady = true;
            _connectedCursor?.Dispose(); _connectedCursor = null;
            return false;
        }
        // Strip/quota fitting now shares this allowance. Do not build every connected tree
        // merely to discover that no further choice can be charged in this operation.
        if (work.SubdivisionProbes >= work.MaximumSubdivisionProbes)
        {
            work.TruncateSubdivision();
            ConnectedSearchTruncated = true;
            _connectedReady = true;
            _connectedCursor?.Dispose(); _connectedCursor = null;
            return false;
        }
        var beforeTruncations = work.SubdivisionTruncations;
        var cursor = _connectedCursor ??= new(_networkId, _cells, _goals, _minimumRoomCells);
        try
        {
            if (cursor.TryNext(work, out var layout))
            {
                _connected.Add(layout!);
                return true;
            }
            _connectedReady = true;
            cursor.Dispose(); _connectedCursor = null;
            return false;
        }
        catch
        {
            _connectedReady = true;
            cursor.Dispose(); _connectedCursor = null;
            throw;
        }
        finally { ConnectedSearchTruncated |= work.SubdivisionTruncations != beforeTruncations; }
    }

    public IEnumerator<KsProcgenSizeGoalLayout> GetEnumerator()
    {
        // Ordinary enumeration is a snapshot of the known prefix. Only Candidates may extend it;
        // an intervening explicit advance must not invalidate this passive list enumerator.
        var count = Count;
        for (var index = 0; index < count; index++) yield return this[index];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
