using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private sealed record SourceEntity(int Uid, string PrototypeId, int Parent, Vector2 Position, double Rotation,
        bool Anchored, bool NoRotation, bool IsMap, KsProcgenMapEntityLifecycle Lifecycle, IReadOnlyList<string> Overrides, IReadOnlyList<string> Removed,
        IReadOnlyList<KsProcgenMapEntityReference> References, IReadOnlyList<string> Prototypes, IReadOnlyList<string> Uninspected,
        IReadOnlyList<KsProcgenPrototypeReference> TypedPrototypes, IReadOnlyList<KsProcgenResourceReference> Resources,
        IReadOnlyList<MappingDataNode> OverrideData, IReadOnlyList<KsProcgenMapReferenceLocation> ReferenceLocations,
        IReadOnlyList<string> DefaultComponentTypes, IReadOnlyDictionary<string, bool> DefaultNetworkFlags,
        IReadOnlyList<KsProcgenMapReferenceSet> ReferenceSets,
        IReadOnlyList<KsProcgenMapReferenceShape> ReferenceShapes);
    private sealed record SourcePose(SourceEntity Entity, int GridUid, Vector2 Position, double Rotation, int Depth);
    private readonly record struct SourceDefaults(Vector2 Position, double Rotation, bool Anchored, bool NoRotation, bool IsMap,
        IReadOnlyList<string> ComponentTypes, IReadOnlyDictionary<string, bool> NetworkFlags);
    private sealed class EntityWork(KsProcgenRoomEntityExtractionLimits limits, Action readCheckpoint)
    {
        public readonly KsProcgenRoomEntityExtractionLimits Limits = limits;
        public int Used;
        public int SourceYamlNodes;
        public int Output;
        public int ReferencePathCharacters;
        public int OverrideNodes;
        public int OverrideCharacters;
        public int DefaultImageCharacters;
        public int DefaultPrototypeImages;
        public int SpriteOverrideResourceOccurrences;
        public readonly Dictionary<string, MappingDataNode?> SpriteDefaults = new(StringComparer.Ordinal);
        public readonly Dictionary<string, SourceDefaults> Defaults = new(StringComparer.Ordinal);
        public readonly Dictionary<string, IReadOnlyDictionary<string, MappingDataNode>> EffectiveDefaults = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (KsProcgenCapturedConstructorDefaults Capture, MappingDataNode Fields)?> Constructors = new(StringComparer.Ordinal);
        public readonly List<string> ConstructorEntityReferences = new();
        public readonly List<KsProcgenPrototypeReference> ConstructorTypedReferences = new();
        public readonly List<KsProcgenResourceReference> ConstructorResources = new();
        public bool Spend()
        {
            readCheckpoint();
            return Used++ < Limits.MaximumGraphWork;
        }
        public bool SpendMany(int amount)
        {
            readCheckpoint();
            if (amount < 0 || amount > Limits.MaximumGraphWork - Used)
            { Used = Limits.MaximumGraphWork + 1; return false; }
            Used += amount; return true;
        }
    }

    private bool TryExtractRoomEntitiesObservedCore(KsProcgenProject project, KsProcgenRoomMapManifest source,
        out KsProcgenRoomEntityExtraction? extraction, out KsProcgenIssue? issue,
        KsProcgenRoomEntityExtractionLimits? limits = null, CancellationToken cancellationToken = default)
    {
        extraction = null; issue = null; limits ??= new();
        if (project == null || source == null || limits.MaximumMaskCellProbes is < 0 or > 2_097_152 ||
            limits.MaximumGraphWork is < 0 or > 4_194_304 ||
            limits.MaximumReferencePathCharacters is < 0 or > 16_777_216 || limits.MaximumParentDepth is < 1 or > 512 ||
            limits.MaximumExtractedEntities is < 0 or > 65_536 ||
            limits.MaximumOverrideNodes is < 0 or > 1_048_576 || limits.MaximumOverrideCharacters is < 0 or > 16_777_216 ||
            limits.MaximumOverrideDepth is < 1 or > 128 || limits.MaximumDefaultImageCharacters is < 0 or > 16_777_216)
            return Reject("InvalidRoomEntityExtractionInput", "Extraction needs captured input and bounded work/depth/output limits.", out issue);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_definitions.Matches(source.Definitions, out issue)) return false;
            if (!TryReconcileRoomMasks(project, source, out var masks, out issue,
                    maximumCellProbes: limits.MaximumMaskCellProbes, cancellationToken: cancellationToken)) return false;
            var work = new EntityWork(limits, _readOperations.ReadCheckpoint);
            var poses = new Dictionary<string, IReadOnlyList<SourcePose>>(StringComparer.Ordinal);
            var sources = new Dictionary<string, Dictionary<int, SourceEntity>>(StringComparer.Ordinal);
            foreach (var map in source.Maps)
            {
                if (!TryReadSourceEntities(map, source.Definitions, source.Limits, work, cancellationToken, out var entities, out issue) ||
                    !TryResolveSourcePoses(map, entities!, work, cancellationToken, out var resolved, out issue)) return false;
                poses.Add(map.ResourcePath, resolved!);
                sources.Add(map.ResourcePath, entities!);
            }
            var prototypeIds = source.Definitions.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Entity).Select(root => root.PrototypeId);
            var referenceIds = source.Definitions.EntityReferenceSeeds.Concat(sources.Values.SelectMany(entities => entities.Values).SelectMany(entity => entity.Prototypes));
            var tileIds = source.Definitions.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Tile).Select(root => root.PrototypeId);
            var typedIds = source.Definitions.TypedReferenceSeeds.Concat(sources.Values.SelectMany(entities => entities.Values).SelectMany(entity => entity.TypedPrototypes));
            var resourceReferences = source.Definitions.ResourceReferenceSeeds.Concat(sources.Values.SelectMany(entities => entities.Values).SelectMany(entity => entity.Resources));
            if (!_definitions.TryCaptureWithReferences(prototypeIds, tileIds, referenceIds, out var definitions, out issue, limits: source.Definitions.Limits,
                    dependencyRoots: source.Definitions.DependencyRoots, typedReferenceSeeds: typedIds, resourceReferenceSeeds: resourceReferences,
                    cancellationToken: cancellationToken)) return false;
            if (source.Definitions.ResolvedSources.Count != 0)
            {
                if (!_definitions.TryBindResolvedSources(definitions!, source.Definitions.ResolvedSources.Select(binding => binding.CopyRequest()),
                        out var boundDefinitions, out issue, cancellationToken: cancellationToken)) return false;
                definitions = boundDefinitions;
            }
            var rooms = new List<KsProcgenExtractedRoomEntities>();
            foreach (var mask in masks!.Rooms)
            {
                var selected = new Dictionary<int, bool>();
                foreach (var pose in poses[mask.ResourcePath])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!work.Spend()) return EntityBudget(out issue);
                    if (pose.GridUid != mask.GridYamlUid || pose.Entity.Uid == mask.GridYamlUid) continue;
                    var cell = new Vector2i((int) MathF.Floor(pose.Position.X), (int) MathF.Floor(pose.Position.Y));
                    var inside = mask.Cells.Contains(cell);
                    if (pose.Entity.Parent != mask.GridYamlUid &&
                        (!selected.TryGetValue(pose.Entity.Parent, out var parentInside) || parentInside != inside))
                        return Reject("RoomMapExtractionCutsHierarchy", "A room extraction must contain or exclude complete non-grid transform branches.", out issue);
                    selected.Add(pose.Entity.Uid, inside);
                }
                var members = new List<KsProcgenExtractedMapEntity>();
                foreach (var pose in poses[mask.ResourcePath])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!work.Spend()) return EntityBudget(out issue);
                    if (!selected.GetValueOrDefault(pose.Entity.Uid)) continue;
                    if (!CheckSelectedReferences(pose.Entity, mask.GridYamlUid, selected, sources[mask.ResourcePath], work, out issue)) return false;
                    if (work.Output++ >= limits.MaximumExtractedEntities)
                        return Reject("RoomEntityExtractionOutputBudget", "Cumulative selected members exceed the extraction allowance.", out issue);
                    var entity = pose.Entity;
                    if (!TryCaptureOverrideImages(entity, work, cancellationToken, out var images, out issue) ||
                        !TryCaptureClientSprite(entity, work, out var spriteImage, out issue)) return false;
                    var requiredComponents = new HashSet<string>(StringComparer.Ordinal) { "MetaData", "Transform" };
                    foreach (var name in entity.DefaultComponentTypes.Concat(entity.Overrides))
                    {
                        if (!work.Spend()) return EntityBudget(out issue);
                        requiredComponents.Add(name);
                    }
                    requiredComponents.ExceptWith(entity.Removed);
                    if (!TryCaptureSourceConstructors(entity, requiredComponents, definitions!, work, cancellationToken,
                            out var constructorImages, out var constructorFields, out var constructorGaps, out issue)) return false;
                    bool SpendNetwork() { cancellationToken.ThrowIfCancellationRequested(); return work.Spend(); }
                    if (!KsProcgenComponentNetworkContract.TryCapture(requiredComponents.Except(constructorGaps, StringComparer.Ordinal), entity.DefaultNetworkFlags,
                            entity.OverrideData.ToDictionary(component => component.Get<ValueDataNode>("type").Value,
                                StringComparer.Ordinal), Factory, _serialization, SpendNetwork, out var network, constructorDefaults: constructorFields))
                        return EntityBudget(out issue);
                    if (!TryCaptureEffectiveReferences(entity, definitions!, constructorFields, constructorGaps, work, cancellationToken,
                            out var effective, out issue)) return false;
                    members.Add(new(entity.Uid, entity.PrototypeId, entity.Parent, entity.Position, entity.Rotation,
                        pose.Position, pose.Position - new Vector2((float) mask.SourceOrigin.X, (float) mask.SourceOrigin.Y),
                        pose.Rotation, entity.Anchored, entity.NoRotation, entity.Overrides, entity.Removed, effective.References, effective.Uninspected,
                        componentOverrides: images, referenceLocations: effective.Locations, requiredComponentTypes: requiredComponents,
                        componentNetwork: network, referenceSets: effective.Sets, referenceShapes: effective.Shapes,
                        overrideReferenceContract: new(entity.ReferenceLocations, entity.ReferenceSets, entity.ReferenceShapes), constructorDefaults: constructorImages,
                        sourceLifecycle: entity.Lifecycle, clientSpriteImage: spriteImage));
                }
                rooms.Add(new(mask, members));
            }
            if (work.ConstructorEntityReferences.Count != 0 || work.ConstructorTypedReferences.Count != 0 || work.ConstructorResources.Count != 0)
            {
                if (!_definitions.TryCaptureWithReferences(prototypeIds, tileIds,
                        referenceIds.Concat(work.ConstructorEntityReferences), out var expanded, out issue,
                        limits: source.Definitions.Limits, dependencyRoots: source.Definitions.DependencyRoots,
                        typedReferenceSeeds: typedIds.Concat(work.ConstructorTypedReferences),
                        resourceReferenceSeeds: resourceReferences.Concat(work.ConstructorResources),
                        cancellationToken: cancellationToken)) return false;
                if (source.Definitions.ResolvedSources.Count != 0)
                {
                    if (!_definitions.TryBindResolvedSources(expanded!, source.Definitions.ResolvedSources.Select(binding => binding.CopyRequest()),
                            out var boundExpanded, out issue, cancellationToken: cancellationToken)) return false;
                    expanded = boundExpanded;
                }
                definitions = expanded;
            }
            if (!_definitions.Matches(source.Definitions, out issue) || !_definitions.Matches(definitions!, out issue)) return false;
            extraction = new(source.ContentHash, definitions!, rooms, masks.CellProbes, work.Used,
                defaultPrototypeImages: work.DefaultPrototypeImages, defaultImageCharacters: work.DefaultImageCharacters,
                overrideNodes: work.OverrideNodes, overrideCharacters: work.OverrideCharacters, referencePathCharacters: work.ReferencePathCharacters,
                sourceYamlNodes: work.SourceYamlNodes, constants: masks.Constants); return true;
        }
        catch (OperationCanceledException)
        { return Reject("RoomEntityExtractionCancelled", "Source entity extraction was cancelled.", out issue); }
        catch (KsProcgenCapturedPrototypeException exception)
        { return Reject(exception.Code, "Detached source/constructor inspection could not complete within its supported format and work policy.", out issue); }
        catch (Exception exception)
        {
            Log.Debug($"Source entity extraction failed: {exception}");
            return Reject("UnsupportedRoomEntitySource", "Source entity data could not be decoded without instantiation.", out issue);
        }
    }

    private bool TryReadSourceEntities(KsProcgenCapturedRoomMap map, KsProcgenPrototypeManifest definitions,
        KsProcgenRoomMapCaptureLimits captureLimits, EntityWork work, CancellationToken cancellationToken,
        out Dictionary<int, SourceEntity>? entities, out KsProcgenIssue? issue)
    {
        entities = null; issue = null;
        using var stream = map.OpenRead();
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
        if (!TryReadMapDocument(reader, captureLimits, ref work.SourceYamlNodes, cancellationToken, out var root, out issue)) return false;
        var result = new Dictionary<int, SourceEntity>();
        foreach (var group in root!.Get<SequenceDataNode>("entities").Cast<MappingDataNode>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Spend()) return EntityBudget(out issue);
            var rows = group.Get<SequenceDataNode>("entities");
            if (rows.Count == 0) continue;
            var prototypeId = group.Get<ValueDataNode>("proto").Value;
            if (!TryReadSourceDefaults(prototypeId, definitions, work, cancellationToken, out var defaults, out issue)) return false;
            foreach (var row in rows.Cast<MappingDataNode>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!work.Spend()) return EntityBudget(out issue);
                if (!TryReadSourceLifecycle(root, row, out var lifecycle, out issue)) return false;
                var position = defaults.Position;
                var rotation = defaults.Rotation;
                var anchored = defaults.Anchored; var noRotation = defaults.NoRotation;
                var parent = 0; var overrides = new List<string>(); var removed = new List<string>();
                var references = new List<KsProcgenMapEntityReference>(); var prototypeIds = new List<string>();
                var referenceLocations = new List<KsProcgenMapReferenceLocation>();
                var referenceSets = new List<KsProcgenMapReferenceSet>();
                var referenceShapes = new List<KsProcgenMapReferenceShape>();
                var typedPrototypes = new List<KsProcgenPrototypeReference>();
                var resources = new List<KsProcgenResourceReference>();
                var uninspected = new List<string>();
                if (row.TryGet<SequenceDataNode>("components", out var components))
                foreach (var component in components.Cast<MappingDataNode>())
                {
                    if (!work.Spend()) return EntityBudget(out issue);
                    var type = component.Get<ValueDataNode>("type").Value; overrides.Add(type);
                    if (type != "Transform") continue;
                    if (component.TryGet<ValueDataNode>("parent", out var parentNode) && parentNode.Value != "invalid" &&
                        (!Integer(component, "parent", out parent) || parent < 1))
                        return Reject("InvalidRoomEntityParent", "Transform parents must be invalid or positive map-local entity IDs.", out issue);
                    if (component.Has("parent") && parentNode == null)
                        return Reject("InvalidRoomEntityParent", "Transform parent references must be scalar values.", out issue);
                    if (component.Has("pos")) position = _serialization.Read<Vector2>(component["pos"]);
                    if (component.Has("rot")) rotation = _serialization.Read<Angle>(component["rot"]).Theta;
                    if (component.Has("anchored")) anchored = _serialization.Read<bool>(component["anchored"]);
                    if (component.Has("noRot")) noRotation = _serialization.Read<bool>(component["noRot"]);
                }
                if (row.Has("missingComponents"))
                {
                    var overridden = overrides.ToHashSet(StringComparer.Ordinal);
                    var removedNames = new HashSet<string>(StringComparer.Ordinal);
                    if (!row.TryGet<SequenceDataNode>("missingComponents", out var missing))
                        return Reject("InvalidRoomEntityComponentRemoval", "Removed component names require a sequence.", out issue);
                    foreach (var missingNode in missing)
                    {
                        if (!work.Spend()) return EntityBudget(out issue);
                        if (missingNode is not ValueDataNode name || !KnownSourceComponent(name.Value) || !removedNames.Add(name.Value) || overridden.Contains(name.Value))
                            return Reject("InvalidRoomEntityComponentRemoval", "Removed component types must be known, unique and not overridden.", out issue);
                        if (name.Value is "Transform" or "MetaData" or "MapGrid" or "Map")
                            return Reject("UnsupportedRoomEntityCoreRemoval", "Source extraction cannot remove transform/map/grid components.", out issue);
                        removed.Add(name.Value);
                    }
                }
                if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !double.IsFinite(rotation) || noRotation && rotation != 0.0)
                    return Reject("InvalidRoomEntityTransform", "Source poses must be finite and respect no-local-rotation constraints.", out issue);
                var uid = row.Get<ValueDataNode>("uid").AsInt();
                if (row.TryGet<SequenceDataNode>("components", out var componentNodes))
                foreach (var component in componentNodes.Cast<MappingDataNode>())
                {
                    if (definitions.Limits.Resources.CaptureDeclaredSpriteResources && component.Get<ValueDataNode>("type").Value == "Sprite" &&
                        !TryObserveSourceSprite(prototypeId, component, definitions, work, resources, cancellationToken, out issue)) return false;
                    if (!TryInspectComponentReferences(uid, component, references, referenceLocations, referenceSets, referenceShapes, prototypeIds, typedPrototypes, resources, uninspected, work, cancellationToken, out issue)) return false;
                }
                result.Add(uid, new(uid, prototypeId, parent, position, rotation, anchored, noRotation,
                    defaults.IsMap || overrides.Contains("Map"), lifecycle!, overrides.AsReadOnly(), removed.AsReadOnly(),
                    references.AsReadOnly(), prototypeIds.AsReadOnly(), uninspected.AsReadOnly(), typedPrototypes.AsReadOnly(), resources.AsReadOnly(),
                    row.TryGet<SequenceDataNode>("components", out var data) ? data.Cast<MappingDataNode>().ToArray() : [], referenceLocations.AsReadOnly(),
                    defaults.ComponentTypes, defaults.NetworkFlags, referenceSets.AsReadOnly(), referenceShapes.AsReadOnly()));
            }
        }
        entities = result; return true;
    }

    private static bool EntityBudget(out KsProcgenIssue? issue) =>
        Reject("RoomEntityExtractionGraphBudget", "Source entity traversal exhausted its shared work allowance.", out issue);
}
