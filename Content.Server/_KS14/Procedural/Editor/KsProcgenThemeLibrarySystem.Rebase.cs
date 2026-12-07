using System.Globalization;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Atmos.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeLibrarySystem
{
    /// <summary>Bounded literal declaration comparison; never grants native validation authority.</summary>
    internal string[] DescribeElectricalRebase(KsProcgenUtilityDraft? before, KsProcgenUtilityDraft after)
    {
        if (!ReviewLines(before, out var previous, out var issue) || !ReviewLines(after, out var current, out issue))
            return ["! " + issue];
        var rows = new List<string>();
        var changes = 0;
        const int maximumPairs = 16;
        for (var index = 0; index < Math.Max(previous.Length, current.Length); index++)
        {
            var oldLine = index < previous.Length ? previous[index] : string.Empty;
            var newLine = index < current.Length ? current[index] : string.Empty;
            if (oldLine == newLine) continue;
            changes++;
            if (changes > maximumPairs) continue;
            var number = (index + 1).ToString(CultureInfo.InvariantCulture);
            rows.Add(number + " - " + Clip(oldLine));
            rows.Add(number + " + " + Clip(newLine));
        }
        if (changes > maximumPairs) rows.Add("? " + (changes - maximumPairs).ToString(CultureInfo.InvariantCulture));
        return rows.ToArray();
    }

    private bool ReviewLines(KsProcgenUtilityDraft? context, out string[] lines, out string? issue)
    {
        lines = []; issue = null;
        if (context?.TryElectrical(KsProcgenThemeUtilityValues.ElectricalBaseId, out var baseline) != true) return true;
        var spec = new KsProcgenUtilityDraftSpec
        {
            DocumentId = "ElectricalBaseReview", Revision = 0,
            Electrical = new() { [KsProcgenThemeUtilityValues.ElectricalBaseId] = baseline!.CopySpec() },
        };
        if (!KsProcgenUtilityDraft.TrySnapshot(spec, id => ProtoMan.HasIndex<GasPrototype>(id), id => ProtoMan.HasIndex<EntityPrototype>(id), out var snapshot, out var failure) ||
            !_authoredDocuments.TryExportUtilities(snapshot!, out var source, out failure))
        { issue = failure?.Code ?? "ElectricalRebaseReviewUnavailable"; return false; }
        if (source!.ByteCount > MaximumFileBytes)
        { issue = "ElectricalRebaseReviewBudget"; return false; }
        lines = source.CopyText().Replace("\r\n", "\n").Split('\n');
        return true;
    }

    private static string Clip(string line) => line.Length <= 180 ? line : line[..180] + "?";
}
