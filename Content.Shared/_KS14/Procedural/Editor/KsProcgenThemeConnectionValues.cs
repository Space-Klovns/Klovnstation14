using System.Globalization;
using System.Linq;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

[Serializable, NetSerializable]
public sealed class KsProcgenThemeEntranceValues
{
    public string Id = "1";
    public string Thresholds = "0,0";
    public int Inward;
}

[Serializable, NetSerializable]
public sealed class KsProcgenThemeConnectionAlternative
{
    public string Id = "Configuration1";
    public string Pattern = "1";
    public bool Exact;
    public float Weight = 1f;
}

/// <summary>Local editor intentions for a declared host-entrance contract, never host inspection.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeConnectionValues
{
    public const int MaximumPorts = 16;
    public const int MaximumAlternatives = 8;
    public bool Enabled;
    public List<KsProcgenThemeEntranceValues> Ports = new();
    public List<KsProcgenThemeConnectionAlternative> Alternatives = new();

    public KsProcgenThemeConnectionValues Copy() => new()
    {
        Enabled = Enabled,
        Ports = Ports is { Count: <= MaximumPorts } ? Ports.Select(port => port == null ? null! : new KsProcgenThemeEntranceValues
            { Id = port.Id, Thresholds = port.Thresholds, Inward = port.Inward }).ToList() : null!,
        Alternatives = Alternatives is { Count: <= MaximumAlternatives } ? Alternatives.Select(item => item == null ? null! : new KsProcgenThemeConnectionAlternative
            { Id = item.Id, Pattern = item.Pattern, Exact = item.Exact, Weight = item.Weight }).ToList() : null!,
    };

    public bool TryBuild(out KsProcgenEntranceRequestSpec? domain, out KsProcgenIssue? issue)
    {
        domain = null;
        issue = new("InvalidSceneConnections", "Use bounded named cardinal entrances and complete connection alternatives.");
        if (Ports == null || Ports.Count > MaximumPorts || Alternatives == null || Alternatives.Count > MaximumAlternatives ||
            Ports.Any(port => port == null || port.Id == null || port.Id.Length > 128 || port.Thresholds == null || port.Thresholds.Length > 1024 || port.Inward is < 0 or > 3) ||
            Alternatives.Any(item => item == null || item.Id == null || item.Id.Length > 128 || item.Pattern == null || item.Pattern.Length > 4096 || !float.IsFinite(item.Weight) || item.Weight is < 0 or > 1_000_000f)) return false;
        if (!Enabled) { issue = null; return true; }
        if (Ports.Count == 0 || Alternatives.Count == 0 || Ports.Any(port => !ValidName(port.Id) || port.Inward is < 0 or > 3) ||
            Ports.Select(port => port.Id).Distinct(StringComparer.Ordinal).Count() != Ports.Count ||
            Alternatives.Any(item => !ValidName(item.Id) || !float.IsFinite(item.Weight) || item.Weight is < 0 or > 1_000_000f) ||
            Alternatives.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != Alternatives.Count) return false;
        var entries = new List<KsProcgenEntranceSpec>();
        Vector2i[] normals = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];
        foreach (var port in Ports)
        {
            var spans = port.Thresholds.Split(';');
            if (spans.Length is < 1 or > 64) return false;
            var cells = new List<Vector2i>();
            foreach (var span in spans)
            {
                var pair = span.Split(',');
                if (pair.Length != 2 || !int.TryParse(pair[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ||
                    !int.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ||
                    x is < -1 or > 64 || y is < -1 or > 64) return false;
                cells.Add(new(x, y));
            }
            if (cells.Distinct().Count() != cells.Count) return false;
            entries.Add(new() { PortId = port.Id, ThresholdCells = cells, InwardNormal = normals[port.Inward] });
        }
        var configurations = new List<KsProcgenEntranceConfigurationSpec>();
        foreach (var alternative in Alternatives)
        {
            if (!KsProcgenEntranceShorthand.TryImport(alternative.Pattern, [alternative.Id], out var imported, out issue,
                    mode: alternative.Exact ? KsProcgenEntranceConnectionMode.ExactComponents : KsProcgenEntranceConnectionMode.RequiredConnections)) return false;
            var configuration = imported[0]; configuration.Weight = alternative.Weight; configurations.Add(configuration);
        }
        domain = new() { Entrances = entries, Configurations = configurations };
        issue = null; return true;
    }

    private static bool ValidName(string text) => text.Length > 0 && text.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
}
