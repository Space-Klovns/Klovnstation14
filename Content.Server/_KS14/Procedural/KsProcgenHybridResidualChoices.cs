using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>One search's complete residual tuples, scoped to its exact pending source-cover object.</summary>
internal sealed class KsProcgenHybridResidualChoices(int maximumAttempts)
{
    private KsProcgenPackingResult? _cover;
    private int[] _current = [];
    private int[] _unavailable = [];
    private readonly Queue<int[]> _frontier = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private bool _truncated;
    internal int CoverOrdinal { get; private set; } = -1;
    internal IReadOnlyList<int> Snapshot => Array.AsReadOnly(_current.ToArray());
    internal int Ordinal(int component) => _current[component];

    internal bool Bind(KsProcgenPackingResult? cover, int components)
    {
        if (cover == null || components is < 0 or > 64) return false;
        if (ReferenceEquals(_cover, cover)) return _current.Length == components;
        _cover = cover; CoverOrdinal++; _current = new int[components];
        _unavailable = Enumerable.Repeat(int.MaxValue, components).ToArray();
        _frontier.Clear(); _seen.Clear(); _truncated = false;
        _seen.Add(Key(_current));
        return true;
    }

    internal void MarkUnavailable(int component) => _unavailable[component] = Math.Min(_unavailable[component], _current[component]);

    internal bool Advance(bool expand, out KsProcgenIssue? issue)
    {
        issue = null;
        if (expand)
        for (var index = 0; index < _current.Length; index++)
        {
            var next = _current.ToArray(); next[index]++;
            if (next[index] >= _unavailable[index]) continue;
            if (next[index] > 63) { _truncated = true; continue; }
            var key = Key(next);
            if (_seen.Contains(key)) continue;
            // At most 64 native attempts can expand at most 64 residual axes each. This bounds
            // retained tuples without rejecting the valid early neighbors of a wide frontier.
            if (_seen.Count >= maximumAttempts * 64 + 1) { _truncated = true; continue; }
            _seen.Add(key); _frontier.Enqueue(next);
        }
        while (_frontier.TryDequeue(out var candidate))
        {
            if (candidate.Where((ordinal, index) => ordinal >= _unavailable[index]).Any()) continue;
            _current = candidate; return true;
        }
        if (_truncated) issue = new("HybridResidualChoiceBudget", "The bounded complete residual portfolio was truncated, not proved infeasible.");
        return false;
    }

    private static string Key(IEnumerable<int> values) => string.Join(",", values.Select(value => value.ToString(CultureInfo.InvariantCulture)));
}
