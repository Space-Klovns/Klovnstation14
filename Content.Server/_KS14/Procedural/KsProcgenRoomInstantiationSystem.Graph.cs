using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>Check symbolic graph structure before native allocation, component readers or hooks.</summary>
    private static bool TryValidateSourceGraph(KsProcgenExtractedRoomEntities room,
        KsProcgenReferenceReadbackWork work, CancellationToken cancellationToken, out KsProcgenIssue? issue)
    {
        issue = null;
        bool Spend() { cancellationToken.ThrowIfCancellationRequested(); return work.Spend(); }
        var gridAlias = room.Room.GridYamlUid;
        if (gridAlias <= 0)
            return Reject("RoomInstantiationSourceAlias", "The source grid needs a positive symbolic identity.", out issue);
        var members = new Dictionary<int, KsProcgenExtractedMapEntity>();
        foreach (var member in room.Entities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Spend()) return SourceGraphBudget(out issue);
            if (!TryCheckSourceLifecycle(member, out issue)) return false;
            if (member.YamlUid <= 0 || member.YamlUid == gridAlias || !members.TryAdd(member.YamlUid, member))
                return Reject("RoomInstantiationSourceAlias", "Room member identities must be positive, unique and distinct from the grid.", out issue);
        }
        var children = new Dictionary<int, List<int>>();
        int? mapAlias = null;
        foreach (var member in room.Entities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Spend()) return SourceGraphBudget(out issue);
            if (member.ParentYamlUid == member.YamlUid ||
                member.ParentYamlUid != gridAlias && !members.ContainsKey(member.ParentYamlUid))
                return Reject("RoomInstantiationSourceParent", "Every member must name the source grid or another room member as its parent.", out issue);
            if (!children.TryGetValue(member.ParentYamlUid, out var siblings))
                children.Add(member.ParentYamlUid, siblings = new());
            siblings.Add(member.YamlUid);
            var declaredReferences = new HashSet<(string Component, KsProcgenMapReferenceKind Kind, int Target)>();
            var shapePaths = new HashSet<(string Component, string Path, KsProcgenMapReferenceShapeKind Kind, string Declared)>();
            foreach (var shape in member.ReferenceShapes)
            {
                if (!Spend()) return SourceGraphBudget(out issue);
                if (string.IsNullOrEmpty(shape.ComponentType) || shape.Path == null ||
                    shape.Path.Length != 0 && !shape.Path.StartsWith("/", StringComparison.Ordinal) ||
                    string.IsNullOrEmpty(shape.DeclaredType) || !Enum.IsDefined(shape.Kind) ||
                    shape.IsNull && (shape.Count != null || shape.RuntimeType != null) ||
                    !shape.IsNull && (shape.Kind == KsProcgenMapReferenceShapeKind.Object ?
                        string.IsNullOrEmpty(shape.RuntimeType) || shape.Count != null : shape.RuntimeType != null || shape.Count == null || shape.Count < 0) ||
                    shape.Kind == KsProcgenMapReferenceShapeKind.Pair && !shape.IsNull && shape.Count != 2 ||
                    shape.Kind == KsProcgenMapReferenceShapeKind.Set && !shape.IsNull && shape.Count != 0 ||
                    !shapePaths.Add((shape.ComponentType, shape.Path, shape.Kind, shape.DeclaredType)))
                    return Reject("RoomInstantiationSourceReferenceShape", "Reference shapes need unique typed paths and consistent null/count metadata.", out issue);
                if (shape.MetadataCharacters > int.MaxValue || !work.Spend(amount: (int) shape.MetadataCharacters))
                    return SourceGraphBudget(out issue);
            }
            var setPaths = new HashSet<(string Component, string Path)>();
            foreach (var set in member.ReferenceSets)
            {
                if (!Spend()) return SourceGraphBudget(out issue);
                if (string.IsNullOrEmpty(set.ComponentType) || string.IsNullOrEmpty(set.Path) ||
                    !set.Path.StartsWith("/", StringComparison.Ordinal) || !Enum.IsDefined(set.Kind) ||
                    !setPaths.Add((set.ComponentType, set.Path)))
                    return Reject("RoomInstantiationSourceReferenceSet", "Reference set contracts need unique typed component paths.", out issue);
                if (!work.Spend(amount: set.Path.Length)) return SourceGraphBudget(out issue);
            }
            foreach (var reference in member.References)
            {
                if (!Spend()) return SourceGraphBudget(out issue);
                if (!ValidReference(reference.Kind, reference.TargetYamlUid, allowInvalid: false))
                    return Reject("RoomInstantiationSourceReference", "A captured reference points outside this room's symbolic graph.", out issue);
                declaredReferences.Add((reference.ComponentType, reference.Kind, reference.TargetYamlUid));
            }
            foreach (var location in member.ReferenceLocations)
            {
                if (!Spend()) return SourceGraphBudget(out issue);
                if (location.ComponentType == "Transform" && location.Path == "/v:parent" &&
                    (location.IsNull || location.Kind != KsProcgenMapReferenceKind.Entity || location.TargetYamlUid != member.ParentYamlUid))
                    return Reject("RoomInstantiationSourceParent", "The captured transform parent reference must match the member's parent chain.", out issue);
                if (location.IsNull && location.TargetYamlUid != 0 ||
                    !ValidReference(location.Kind, location.TargetYamlUid, allowInvalid: true) ||
                    location.TargetYamlUid > 0 && !declaredReferences.Contains((location.ComponentType, location.Kind, location.TargetYamlUid)))
                    return Reject("RoomInstantiationSourceReference", "A captured reference location has an invalid symbolic target.", out issue);
            }
        }
        // Iterative traversal handles arbitrarily ordered source rows without recursion. A
        // disconnected parent cycle cannot be reached from the grid and cannot be materialized.
        var pending = new Queue<int>();
        pending.Enqueue(gridAlias);
        var reached = 0;
        while (pending.TryDequeue(out var parent))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!children.TryGetValue(parent, out var descendants)) continue;
            foreach (var child in descendants)
            {
                if (!Spend()) return SourceGraphBudget(out issue);
                reached++;
                pending.Enqueue(child);
            }
        }
        return reached == members.Count || Reject("RoomInstantiationSourceParentCycle",
            "Every member's parent chain must reach the source grid without a cycle.", out issue);

        bool ValidReference(KsProcgenMapReferenceKind kind, int target, bool allowInvalid)
        {
            if (!Enum.IsDefined(kind) || target < 0) return false;
            if (target == 0) return allowInvalid;
            if (kind != KsProcgenMapReferenceKind.Map) return target == gridAlias || members.ContainsKey(target);
            // A copied room belongs to one map. Its owning source-map alias is external to the
            // member/grid set and is rebound to the destination map, never to a fabricated UID.
            if (target == gridAlias || members.ContainsKey(target) || mapAlias.HasValue && mapAlias.Value != target) return false;
            mapAlias = target;
            return true;
        }
    }

    private static bool SourceGraphBudget(out KsProcgenIssue? issue) =>
        Reject("RoomInstantiationReferenceBudget", "Symbolic graph preparation exhausted the shared reference allowance.", out issue);
}
