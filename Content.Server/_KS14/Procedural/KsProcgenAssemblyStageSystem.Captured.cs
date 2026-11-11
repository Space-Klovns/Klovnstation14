using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenAssemblyStageSystem
{
    [Dependency] private KsProcgenPrototypeManifestSystem _definitions = default!;

    private bool TryCaptureInputs(IEnumerable<string> candidateIds, KsProcgenRoomTerrain? terrain,
        out KsProcgenPrototypeManifest? definitions, out IReadOnlyDictionary<string, EntityPrototype>? prototypes,
        out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        definitions = null; prototypes = null; issue = null;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("AssemblyStageCancelled", "Assembly input capture was cancelled."); return false; }
        if (!_definitions.TryCapture(candidateIds.Concat(terrain == null ? [] : new[] { terrain.WallPrototypeId }),
                terrain == null ? [] : new[] { terrain.TilePrototypeId }, out var captured, out issue, cancellationToken: cancellationToken)) return false;
        if (terrain != null && !captured!.Bodies.Any(body => body.Kind == KsProcgenPrototypeBodyKind.Tile &&
                body.PrototypeId == terrain.TilePrototypeId && body.RuntimeTileId == terrain.TileId))
        { issue = new("AssemblyStageTileIdentityDrift", "The prepared terrain must match its captured native tile identity."); return false; }
        var snapshots = new Dictionary<string, EntityPrototype>(StringComparer.Ordinal);
        foreach (var root in captured!.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Entity))
        {
            if (cancellationToken.IsCancellationRequested)
            { issue = new("AssemblyStageCancelled", "Assembly input capture was cancelled."); return false; }
            if (!_definitions.TryCreatePrototypeSnapshot(captured, root.PrototypeId, out var prototype, out issue, cancellationToken: cancellationToken)) return false;
            snapshots.Add(root.PrototypeId, prototype!);
        }
        if (!_definitions.Matches(captured, out issue, cancellationToken: cancellationToken)) return false;
        definitions = captured; prototypes = snapshots;
        return true;
    }

    private string? CapturedContentsIssue(KsProcgenAssemblyStage stage)
    {
        if (!_definitions.Matches(stage.Prototypes, out var issue)) return issue!.Code;
        var components = new KsProcgenPrototypeComponentAudit(stage.Prototypes, EntityManager, Factory);
        foreach (var memberUid in stage.Members.Values.Concat(stage.Walls.Values))
        {
            if (!TryComp(memberUid, out MetaDataComponent? metadata) || metadata.EntityPrototype == null ||
                !_definitions.MatchesSnapshot(stage.Prototypes, metadata.EntityPrototype, out _))
                return "AssemblyStageInstancePrototypeDrift";
            if (components.Inspect(metadata.EntityPrototype.ID, memberUid) is { } componentIssue) return componentIssue;
        }
        return null;
    }

    private static KsProcgenAssemblyStageResult CaptureFailure(KsProcgenIssue issue) =>
        Failure(issue.Code.EndsWith("Budget", StringComparison.Ordinal) ? KsProcgenAssemblyStageStatus.BudgetExceeded :
            issue.Code.EndsWith("Cancelled", StringComparison.Ordinal) ? KsProcgenAssemblyStageStatus.Cancelled :
            issue.Code.StartsWith("Unsupported", StringComparison.Ordinal) ? KsProcgenAssemblyStageStatus.UnsupportedContent :
            KsProcgenAssemblyStageStatus.InvalidInput, issue.Code);
}
