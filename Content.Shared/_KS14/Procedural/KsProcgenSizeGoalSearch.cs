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
    private IReadOnlyList<KsProcgenSizeGoalLayout> _connected = [];
    private bool _connectedReady;
    internal bool ConnectedSearchTruncated { get; private set; }

    internal KsProcgenSizeGoalSearch(IReadOnlyList<KsProcgenSizeGoalLayout> initial)
    { _initial = initial; _connectedReady = true; }

    internal KsProcgenSizeGoalSearch(IReadOnlyList<KsProcgenSizeGoalLayout> initial, string networkId,
        IReadOnlyList<Vector2i> cells, IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells)
    {
        _initial = initial; _networkId = networkId; _minimumRoomCells = minimumRoomCells;
        _cells = KsProcgenReadOnly.Copy(cells);
        _goals = goals.Select(goal => new KsProcgenRoomSizeGoal
        { Id = goal.Id, MinCells = goal.MinCells, MaxCells = goal.MaxCells, TargetCount = goal.TargetCount }).ToReadOnlyList();
    }

    public int Count => _initial.Count + _connected.Count;
    public KsProcgenSizeGoalLayout this[int index] => index < _initial.Count ? _initial[index] : _connected[index - _initial.Count];

    internal bool MayHaveCandidateAfter(int ordinal) => ordinal + 1 < Count || !_connectedReady;

    internal bool TryGetFirst(KsProcgenPartitionWorkBudget? work, out KsProcgenSizeGoalLayout? layout)
    {
        if (_initial.Count == 0 && work != null) EnsureConnected(work);
        layout = Count == 0 ? null : this[0];
        return layout != null;
    }

    internal IEnumerable<KsProcgenSizeGoalLayout> Candidates(KsProcgenPartitionWorkBudget work)
    {
        foreach (var layout in _initial) yield return layout;
        EnsureConnected(work);
        foreach (var layout in _connected) yield return layout;
    }

    private void EnsureConnected(KsProcgenPartitionWorkBudget work)
    {
        if (_connectedReady) return;
        _connectedReady = true;
        if (_networkId == null || work.ExhaustedCode != null) return;
        var beforeTruncations = work.SubdivisionTruncations;
        _connected = KsProcgenConnectedSizeGoalSubdivision.Propose(_networkId, _cells, _goals, _minimumRoomCells, work);
        ConnectedSearchTruncated = work.SubdivisionTruncations != beforeTruncations;
    }

    public IEnumerator<KsProcgenSizeGoalLayout> GetEnumerator()
    {
        foreach (var layout in _initial) yield return layout;
        foreach (var layout in _connected) yield return layout;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
