#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Golden;

/// <summary>
///     What a generated map is, as text: named sections of canonical lines (sorted, or in an order the generator
///         promises), and the digest of them that a golden test records. A digest is one <c>name=count:hash</c> per
///         section, so a mismatch says which section changed and whether lines were added or lost, not only that
///         something did. Nothing in a line may depend on entity uids, enumeration order, the clock or the machine.
/// </summary>
public sealed class KsRaidGoldenSnapshot
{
    private const int HashLength = 12;

    private readonly List<(string Name, List<string> Lines)> _sections = new();

    public IReadOnlyList<(string Name, List<string> Lines)> Sections => _sections;

    public void AddSection(string name, List<string> lines)
    {
        _sections.Add((name, lines));
    }

    /// <summary>
    ///     Every section as <c>name=count:hash</c>, space separated: the text recorded in the golden table.
    /// </summary>
    public string Digest()
    {
        return string.Join(' ', _sections.Select(section => $"{section.Name}={section.Lines.Count}:{HashOf(section.Lines)}"));
    }

    /// <summary>
    ///     Writes every section to a text file, one line a line, under a header naming the section.
    /// </summary>
    public string ToText()
    {
        var builder = new StringBuilder();
        foreach (var (name, lines) in _sections)
        {
            builder.Append("## ").Append(name).Append('\n');
            foreach (var line in lines)
            {
                builder.Append(line).Append('\n');
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Which sections of this snapshot differ from the ones recorded as <paramref name="recordedDigest"/>, and how.
    /// </summary>
    public List<string> DescribeDifferences(string recordedDigest)
    {
        var recorded = recordedDigest.Split(' ', System.StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1]);

        var differences = new List<string>();
        foreach (var (name, lines) in _sections)
        {
            var now = $"{lines.Count}:{HashOf(lines)}";
            if (!recorded.TryGetValue(name, out var before))
                differences.Add($"section '{name}' is new ({now})");
            else if (before != now)
                differences.Add($"section '{name}' was {before}, is {now} (lines:hash)");
        }

        foreach (var name in recorded.Keys.Where(key => _sections.All(section => section.Name != key)))
        {
            differences.Add($"section '{name}' is gone");
        }

        return differences;
    }

    /// <summary>
    ///     The first line, in any section, where this snapshot differs from <paramref name="baselineText"/> (a
    ///         <see cref="ToText"/> of the baseline), with a few lines either side. Null if they are the same.
    /// </summary>
    public string? FirstDifferenceFrom(string baselineText)
    {
        var baseline = baselineText.Split('\n');
        var current = ToText().Split('\n');
        var common = Math.Min(baseline.Length, current.Length);

        for (var index = 0; index < common; index++)
        {
            if (baseline[index] == current[index])
                continue;

            var section = current.Take(index + 1).LastOrDefault(line => line.StartsWith("## ")) ?? "?";
            return $"first difference at line {index + 1} ({section}):\n  baseline: {baseline[index]}\n  now:      {current[index]}";
        }

        return baseline.Length == current.Length ? null : $"one is a prefix of the other: baseline {baseline.Length} lines, now {current.Length}";
    }

    private static string HashOf(List<string> lines)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
        return Convert.ToHexString(bytes).Substring(0, HashLength).ToLowerInvariant();
    }
}
