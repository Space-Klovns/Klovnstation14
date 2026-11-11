using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPlanningSystem
{
    /// <summary>Freeze every candidate before room/configuration/core selection inspects capabilities.</summary>
    private bool TrySelectPlanningInputs(KsProcgenThemeCatalog content, KsProcgenThemeCatalog? utilityContent,
        KsProcgenElectricalProfile? electrical, KsProcgenPrototypeManifest? supplied,
        out KsProcgenPrototypeManifest? manifest, out IReadOnlyDictionary<string, EntityPrototype>? prototypes,
        out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        prototypes = null;
        var catalogs = utilityContent == null ? new[] { content } : new[] { content, utilityContent };
        var candidates = catalogs.SelectMany(catalog => catalog.CandidateEntityIds())
            .Concat(electrical == null ? [] : ElectricalPrototypeIds(electrical))
            .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (!_prototypeManifestSystem.TrySelectCandidates(supplied, candidates,
                catalogs.SelectMany(catalog => catalog.CandidateTileIds()), out manifest, out issue, cancellationToken: cancellationToken)) return false;
        var snapshots = new Dictionary<string, EntityPrototype>(StringComparer.Ordinal);
        foreach (var id in candidates)
        {
            if (!_prototypeManifestSystem.TryCreatePrototypeSnapshot(manifest!, id, out var snapshot, out issue, cancellationToken: cancellationToken)) return false;
            snapshots.Add(id, snapshot!);
        }
        if (!_prototypeManifestSystem.Matches(manifest!, out issue, cancellationToken: cancellationToken)) return false;
        prototypes = snapshots;
        return true;
    }

    /// <summary>Discard placements on drift while preserving nonrefundable reported search work.</summary>
    private static KsProcgenOwnedInteriorResult ContextFailure(KsProcgenOwnedInteriorResult proposal, KsProcgenIssue issue) => new()
    {
        Status = issue.Code.EndsWith("Cancelled", StringComparison.Ordinal) ? KsProcgenOwnedPlanStatus.Cancelled :
            issue.Code.EndsWith("Budget", StringComparison.Ordinal) ? KsProcgenOwnedPlanStatus.BudgetExceeded : KsProcgenOwnedPlanStatus.Rejected,
        Issue = issue,
        Stages = proposal.Stages, Fallbacks = proposal.Fallbacks, Attempts = proposal.Attempts,
        ExpandedCells = proposal.ExpandedCells, FurnishingProbes = proposal.FurnishingProbes,
        OrderProbes = proposal.OrderProbes, PartitionMerges = proposal.PartitionMerges,
        PartitionSeamProbes = proposal.PartitionSeamProbes, FixtureSelections = proposal.FixtureSelections,
        SubdivisionProbes = proposal.SubdivisionProbes, SubdivisionSearchTruncated = proposal.SubdivisionSearchTruncated,
        ConfigurationProbes = proposal.ConfigurationProbes, UtilityRoomChoices = proposal.UtilityRoomChoices,
        PartitionChoices = proposal.PartitionChoices, QuotaChoice = proposal.QuotaChoice,
        InfrastructureHomeCount = proposal.InfrastructureHomeCount, InfrastructureHomeOrdinal = proposal.InfrastructureHomeOrdinal,
    };
}
