using System.Globalization;
using System.Linq;

namespace Content.Shared._KS14.Procedural;

internal enum KsProcgenGeometryChoiceKind : byte { Utility, Partition, Quota }
internal readonly record struct KsProcgenGeometryChoiceKey(KsProcgenGeometryChoiceKind Kind, string NetworkId);

/// <summary>Canonical search coordinates, never permission or reusable placement artifacts.</summary>
internal static class KsProcgenGeometryChoices
{
    internal static string Identity(IReadOnlyDictionary<KsProcgenGeometryChoiceKey, int> choices,
        KsProcgenGeometryChoiceKey? except = null) => string.Join(";", choices
        .Where(pair => pair.Value != 0 && pair.Key != except)
        .OrderBy(pair => pair.Key.Kind).ThenBy(pair => pair.Key.NetworkId, StringComparer.Ordinal)
        .Select(pair => ((int) pair.Key.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
            pair.Key.NetworkId.Length.ToString(CultureInfo.InvariantCulture) + ":" + pair.Key.NetworkId + "=" +
            pair.Value.ToString(CultureInfo.InvariantCulture)));

    internal static IReadOnlyDictionary<string, int> NetworkOrdinals(
        IReadOnlyDictionary<KsProcgenGeometryChoiceKey, int> choices, KsProcgenGeometryChoiceKind kind) =>
        choices.Where(pair => pair.Key.Kind == kind)
            .ToDictionary(pair => pair.Key.NetworkId, pair => pair.Value, StringComparer.Ordinal);
}

/// <summary>Rank among complete candidates in one quota/network portfolio: exact candidates, then fallbacks.</summary>
public sealed record KsProcgenPartitionChoice(string NetworkId, int Ordinal, bool Selected, string? IssueCode)
{
    public bool HasMore { get; init; } = true;
    public bool SearchTruncated { get; init; }
}

/// <summary>Selected complete request-wide quota assignment, separate from network-local proposals.</summary>
public sealed record KsProcgenQuotaChoice(int Ordinal, string AllocationId, bool Selected, bool SearchTruncated);
