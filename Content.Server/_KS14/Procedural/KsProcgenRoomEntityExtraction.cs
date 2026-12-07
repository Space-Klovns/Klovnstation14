using System.Linq;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Content.Server._KS14.Procedural;

public enum KsProcgenMapReferenceKind : byte { Entity, NetworkEntity, Map }
public sealed record KsProcgenMapEntityReference(string ComponentType, KsProcgenMapReferenceKind Kind, int TargetYamlUid);

/// <summary>
/// Typed validation location. Each segment is /v:escaped-key (mapping value), /k:escaped-key
/// (mapping key) or /s:index (sequence element); keys use JSON Pointer ~0/~1 escaping.
/// Target zero denotes an explicitly authored invalid reference; IsNull distinguishes nullable nulls.
/// </summary>
public sealed record KsProcgenMapReferenceLocation(string ComponentType, KsProcgenMapReferenceKind Kind,
    int TargetYamlUid, string Path, bool IsNull = false);
/// <summary>Explicit authored scalar-reference set, including null and empty containers without element slots.</summary>
public sealed record KsProcgenMapReferenceSet(string ComponentType, string Path, KsProcgenMapReferenceKind Kind,
    bool NullableElements, bool IsNull);

/// <summary>Shape of a declared reference-bearing value, independently observed beside its leaf slots.</summary>
public enum KsProcgenMapReferenceShapeKind : byte { Object, Pair, Sequence, Dictionary, Set }
public sealed record KsProcgenMapReferenceShape(string ComponentType, string Path,
    KsProcgenMapReferenceShapeKind Kind, string DeclaredType, string? RuntimeType, bool IsNull, int? Count)
{
    internal long MetadataCharacters => (long) Path.Length + DeclaredType.Length + (RuntimeType?.Length ?? 0);
}

/// <summary>Immutable, canonical map override data; references remain symbolic until instance remapping.</summary>
public sealed record KsProcgenMapComponentOverride(string ComponentType, string CanonicalBody);
/// <summary>Final authored network flag before applying native registration's Networked setting.</summary>
public sealed record KsProcgenMapComponentNetwork(string ComponentType, bool NetSyncEnabled)
{
    /// <summary>Null for a component absent from the source prototype's captured registry.</summary>
    public bool? PrototypeNetSyncEnabled { get; init; }
}

public sealed record KsProcgenRoomEntityExtractionLimits
{
    public int MaximumMaskCellProbes { get; init; } = 524_288;
    public int MaximumGraphWork { get; init; } = 1_048_576;
    public int MaximumReferencePathCharacters { get; init; } = 1_048_576;
    public int MaximumParentDepth { get; init; } = 128;
    public int MaximumExtractedEntities { get; init; } = 4096;
    public int MaximumOverrideNodes { get; init; } = 262_144;
    public int MaximumOverrideCharacters { get; init; } = 4_194_304;
    public int MaximumOverrideDepth { get; init; } = 64;
    public int MaximumDefaultImageCharacters { get; init; } = 4_194_304;
}

/// <summary>Native map-format lifecycle metadata, retained independently of component overrides.</summary>
public sealed record KsProcgenMapEntityLifecycle(bool MapInitialized, bool Paused);

/// <summary>Detached source overrides, locators and transform witnesses, not a spawned or copy-authorized entity.</summary>
public sealed class KsProcgenExtractedMapEntity
{
    internal KsProcgenExtractedMapEntity(int yamlUid, string prototypeId, int parentYamlUid,
        Vector2 localPosition, double localRotation, Vector2 gridPosition, Vector2 roomPosition, double gridRotation,
        bool anchored, bool noLocalRotation, IEnumerable<string> overrides, IEnumerable<string> removed,
        IEnumerable<KsProcgenMapEntityReference> references, IEnumerable<string> uninspected,
        IEnumerable<KsProcgenMapComponentOverride> componentOverrides,
        IEnumerable<KsProcgenMapReferenceLocation>? referenceLocations = null,
        IEnumerable<string>? requiredComponentTypes = null,
        IEnumerable<KsProcgenMapComponentNetwork>? componentNetwork = null,
        IEnumerable<KsProcgenMapReferenceSet>? referenceSets = null,
        IEnumerable<KsProcgenMapReferenceShape>? referenceShapes = null,
        KsProcgenMapOverrideReferenceContract? overrideReferenceContract = null,
        IEnumerable<KsProcgenMapComponentOverride>? constructorDefaults = null,
        KsProcgenMapEntityLifecycle? sourceLifecycle = null, string? clientSpriteImage = null)
    {
        SourceLifecycle = sourceLifecycle;
        ClientSpriteImage = clientSpriteImage;
        HasConstructorDefaultContract = constructorDefaults != null;
        ConstructorDefaults = Array.AsReadOnly((constructorDefaults ?? []).OrderBy(image => image.ComponentType, StringComparer.Ordinal).ToArray());
        OverrideReferenceContract = overrideReferenceContract;
        HasReferenceShapeContract = referenceShapes != null;
        ReferenceShapes = Array.AsReadOnly((referenceShapes ?? []).OrderBy(shape => shape.ComponentType, StringComparer.Ordinal)
            .ThenBy(shape => shape.Path, StringComparer.Ordinal).ThenBy(shape => shape.Kind)
            .ThenBy(shape => shape.DeclaredType, StringComparer.Ordinal).ToArray());
        HasComponentContract = requiredComponentTypes != null;
        RequiredComponentTypes = Array.AsReadOnly((requiredComponentTypes ?? []).Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal).ToArray());
        HasNetworkContract = componentNetwork != null;
        ComponentNetwork = Array.AsReadOnly((componentNetwork ?? [])
            .OrderBy(component => component.ComponentType, StringComparer.Ordinal).ToArray());
        ReferenceLocations = Array.AsReadOnly((referenceLocations ?? []).OrderBy(location => location.ComponentType, StringComparer.Ordinal)
            .ThenBy(location => location.Path, StringComparer.Ordinal).ThenBy(location => location.Kind)
            .ThenBy(location => location.TargetYamlUid).ToArray());
        ReferenceSets = Array.AsReadOnly((referenceSets ?? []).OrderBy(set => set.ComponentType, StringComparer.Ordinal)
            .ThenBy(set => set.Path, StringComparer.Ordinal).ToArray());
        ComponentOverrides = Array.AsReadOnly(componentOverrides.OrderBy(component => component.ComponentType, StringComparer.Ordinal).ToArray());
        YamlUid = yamlUid; PrototypeId = prototypeId; ParentYamlUid = parentYamlUid;
        LocalPosition = localPosition; LocalRotationRadians = localRotation;
        GridPosition = gridPosition; RoomPosition = roomPosition; GridRotationRadians = gridRotation; Anchored = anchored; NoLocalRotation = noLocalRotation;
        OverrideComponentTypes = Array.AsReadOnly(overrides.OrderBy(name => name, StringComparer.Ordinal).ToArray());
        RemovedComponentTypes = Array.AsReadOnly(removed.OrderBy(name => name, StringComparer.Ordinal).ToArray());
        References = Array.AsReadOnly(references.Distinct().OrderBy(reference => reference.ComponentType, StringComparer.Ordinal)
            .ThenBy(reference => reference.Kind).ThenBy(reference => reference.TargetYamlUid).ToArray());
        UninspectedComponentTypes = Array.AsReadOnly(uninspected.Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }
    /// <summary>Null legacy captures cannot authorize native loading. Staging temporarily overrides pause state.</summary>
    public KsProcgenMapEntityLifecycle? SourceLifecycle { get; }
    internal string? ClientSpriteImage { get; }
    public int YamlUid { get; }
    public string PrototypeId { get; }
    public int ParentYamlUid { get; }
    public Vector2 LocalPosition { get; }
    public double LocalRotationRadians { get; }
    public Vector2 GridPosition { get; }
    /// <summary>Composed grid position minus the room's source origin, before placement/rotation.</summary>
    public Vector2 RoomPosition { get; }
    public double GridRotationRadians { get; }
    public bool Anchored { get; }
    public bool NoLocalRotation { get; }
    /// <summary>Complete source override nodes, including type tags, isolated from mutable parser nodes.</summary>
    public IReadOnlyList<KsProcgenMapComponentOverride> ComponentOverrides { get; }
    public bool HasConstructorDefaultContract { get; }
    /// <summary>Detached defaults for required components absent from the captured prototype registry.</summary>
    public IReadOnlyList<KsProcgenMapComponentOverride> ConstructorDefaults { get; }
    public IReadOnlyList<string> OverrideComponentTypes { get; }
    public IReadOnlyList<string> RemovedComponentTypes { get; }
    /// <summary>False only for legacy internal fixtures; such input cannot authorize native copying.</summary>
    public bool HasComponentContract { get; }
    /// <summary>Captured default/override components which must survive loading and initialization.</summary>
    public IReadOnlyList<string> RequiredComponentTypes { get; }
    public bool HasNetworkContract { get; }
    public IReadOnlyList<KsProcgenMapComponentNetwork> ComponentNetwork { get; }
    /// <summary>Typed references observed by registered component validators, not a complete reference schema.</summary>
    public IReadOnlyList<KsProcgenMapEntityReference> References { get; }
    /// <summary>Effective default/override image slots, preserving separate fields and repeated sequence occurrences.</summary>
    public IReadOnlyList<KsProcgenMapReferenceLocation> ReferenceLocations { get; }
    public IReadOnlyList<KsProcgenMapReferenceSet> ReferenceSets { get; }
    public bool HasReferenceShapeContract { get; }
    public IReadOnlyList<KsProcgenMapReferenceShape> ReferenceShapes { get; }
    /// <summary>Present only when runtime slots describe effective default/override load images.</summary>
    public bool HasEffectiveReferenceContract => OverrideReferenceContract != null && HasReferenceShapeContract;
    public KsProcgenMapOverrideReferenceContract? OverrideReferenceContract { get; }
    /// <summary>Known skipped/invalid overrides. An empty list does not prove a custom validator exposes every reference.</summary>
    public IReadOnlyList<string> UninspectedComponentTypes { get; }
}

public sealed class KsProcgenExtractedRoomEntities
{
    internal KsProcgenExtractedRoomEntities(KsProcgenRoomMapNativeMask mask, IEnumerable<KsProcgenExtractedMapEntity> entities)
    { Room = mask; Entities = Array.AsReadOnly(entities.ToArray()); }
    public KsProcgenRoomMapNativeMask Room { get; }
    /// <summary>Parents precede their children; IDs remain scoped to this room and source resource.</summary>
    public IReadOnlyList<KsProcgenExtractedMapEntity> Entities { get; }
}

public sealed class KsProcgenRoomEntityExtraction
{
    internal KsProcgenRoomEntityExtraction(string sourceHash, KsProcgenPrototypeManifest definitions,
        IEnumerable<KsProcgenExtractedRoomEntities> rooms, int probes, int graphWork,
        int defaultPrototypeImages = 0, int defaultImageCharacters = 0, int overrideNodes = 0, int overrideCharacters = 0,
        int referencePathCharacters = 0, int sourceYamlNodes = 0, IReadOnlyList<KsProcgenConstantSourceBinding>? constants = null)
    {
        SourceContentHash = sourceHash; Definitions = definitions; Rooms = Array.AsReadOnly(rooms.ToArray()); MaskCellProbes = probes; GraphWork = graphWork;
        OverrideNodes = overrideNodes; OverrideCharacters = overrideCharacters; ReferencePathCharacters = referencePathCharacters;
        SourceYamlNodes = sourceYamlNodes;
        DefaultPrototypeImages = defaultPrototypeImages; DefaultImageCharacters = defaultImageCharacters;
        Constants = Array.AsReadOnly((constants ?? []).ToArray());
        ContentHash = ComputeContentHash();
    }
    public int SchemaVersion => 16;
    public string SourceContentHash { get; }
    public string ContentHash { get; }
    /// <summary>Includes typed entity prototypes discovered in overrides, captured before any materialization.</summary>
    public KsProcgenPrototypeManifest Definitions { get; }
    public IReadOnlyList<KsProcgenExtractedRoomEntities> Rooms { get; }
    public IReadOnlyList<KsProcgenConstantSourceBinding> Constants { get; }
    public int MaskCellProbes { get; }
    public int GraphWork { get; }
    /// <summary>Source parse nodes, including mapping keys, bounded separately by the captured map policy.</summary>
    public int SourceYamlNodes { get; }
    /// <summary>Inspected reference-slot/set paths and shape type metadata, including members outside extracted masks.</summary>
    public int ReferencePathCharacters { get; }
    public int OverrideNodes { get; }
    public int OverrideCharacters { get; }
    public int DefaultPrototypeImages { get; }
    /// <summary>Canonical body and metadata input characters, charged once per reconstructed source prototype.</summary>
    public int DefaultImageCharacters { get; }
    public bool ComponentReferencesVerified => false;
    public bool CopyReady => false;

    private string ComputeContentHash()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var encoding = new UTF8Encoding(false, true);
        void Add(string value)
        {
            var bytes = encoding.GetBytes(value);
            hash.AppendData(Encoding.ASCII.GetBytes(bytes.Length.ToString(CultureInfo.InvariantCulture) + ":"));
            hash.AppendData(bytes);
        }
        void Number(int value) => Add(value.ToString(CultureInfo.InvariantCulture));
        void Real(double value) => Add(value.ToString("R", CultureInfo.InvariantCulture));
        void Point(Vector2 point)
        { Add(point.X.ToString("R", CultureInfo.InvariantCulture)); Add(point.Y.ToString("R", CultureInfo.InvariantCulture)); }
        void Strings(IReadOnlyList<string> values)
        { Number(values.Count); foreach (var value in values) Add(value); }
        // Keep existing archive fingerprints for projects without pinned source bindings.
        Add(Constants.Count == 0 ? "ks-room-entity-extraction-v15" : "ks-room-entity-extraction-v16");
        Add(SourceContentHash); Add(Definitions.ContentHash);
        if (Constants.Count != 0)
        {
            Number(Constants.Count);
            foreach (var constant in Constants)
            {
                Add(constant.AreaId); Add(constant.RegionId); Add(constant.RoomAssetId); Add(constant.SourceSha256);
                Number(constant.Origin.X); Number(constant.Origin.Y); Number(constant.QuarterTurns);
                Number(constant.SourceMask.GridYamlUid);
            }
        }
        Number(Rooms.Count);
        foreach (var room in Rooms)
        {
            var mask = room.Room;
            Add(mask.RoomAssetId); Add(mask.ResourcePath); Number(mask.GridYamlUid);
            Number(mask.SourceOrigin.X); Number(mask.SourceOrigin.Y); Number(mask.Cells.Count);
            foreach (var cell in mask.Cells.OrderBy(cell => cell.Y).ThenBy(cell => cell.X))
            { Number(cell.X); Number(cell.Y); }
            Number(room.Entities.Count);
            foreach (var entity in room.Entities)
            {
                Number(entity.YamlUid); Add(entity.PrototypeId); Number(entity.ParentYamlUid);
                Add(entity.ClientSpriteImage == null ? "absent" : "present");
                if (entity.ClientSpriteImage is { } spriteImage) Add(spriteImage);
                Add(entity.SourceLifecycle == null ? "absent" : "present");
                if (entity.SourceLifecycle is { } lifecycle)
                { Add(lifecycle.MapInitialized ? "1" : "0"); Add(lifecycle.Paused ? "1" : "0"); }
                Point(entity.LocalPosition); Real(entity.LocalRotationRadians); Point(entity.GridPosition);
                Point(entity.RoomPosition); Real(entity.GridRotationRadians);
                Add(entity.Anchored ? "1" : "0"); Add(entity.NoLocalRotation ? "1" : "0");
                Add(entity.HasConstructorDefaultContract ? "1" : "0"); Number(entity.ConstructorDefaults.Count);
                foreach (var component in entity.ConstructorDefaults)
                { Add(component.ComponentType); Add(component.CanonicalBody); }
                Number(entity.ComponentOverrides.Count);
                foreach (var component in entity.ComponentOverrides)
                { Add(component.ComponentType); Add(component.CanonicalBody); }
                Strings(entity.OverrideComponentTypes); Strings(entity.RemovedComponentTypes); Strings(entity.UninspectedComponentTypes);
                Add(entity.HasComponentContract ? "1" : "0"); Strings(entity.RequiredComponentTypes);
                Add(entity.HasNetworkContract ? "1" : "0"); Number(entity.ComponentNetwork.Count);
                foreach (var component in entity.ComponentNetwork)
                {
                    Add(component.ComponentType); Add(component.NetSyncEnabled ? "1" : "0");
                    Add(component.PrototypeNetSyncEnabled is { } original ? original ? "1" : "0" : "none");
                }
                Add(entity.HasEffectiveReferenceContract ? "1" : "0");
                if (entity.OverrideReferenceContract is { } raw)
                {
                    Number(raw.Locations.Count);
                    foreach (var location in raw.Locations)
                    { Add(location.ComponentType); Number((int) location.Kind); Number(location.TargetYamlUid); Add(location.Path); Add(location.IsNull ? "1" : "0"); }
                    Number(raw.Sets.Count);
                    foreach (var set in raw.Sets)
                    { Add(set.ComponentType); Add(set.Path); Number((int) set.Kind); Add(set.NullableElements ? "1" : "0"); Add(set.IsNull ? "1" : "0"); }
                    Number(raw.Shapes.Count);
                    foreach (var shape in raw.Shapes)
                    {
                        Add(shape.ComponentType); Add(shape.Path); Number((int) shape.Kind); Add(shape.DeclaredType);
                        Add(shape.RuntimeType == null ? "0" : "1"); Add(shape.RuntimeType ?? string.Empty);
                        Add(shape.IsNull ? "1" : "0"); Add(shape.Count?.ToString(CultureInfo.InvariantCulture) ?? "none");
                    }
                }
                Number(entity.ReferenceLocations.Count);
                foreach (var location in entity.ReferenceLocations)
                { Add(location.ComponentType); Number((int) location.Kind); Number(location.TargetYamlUid); Add(location.Path); Add(location.IsNull ? "1" : "0"); }
                Add(entity.HasReferenceShapeContract ? "1" : "0"); Number(entity.ReferenceShapes.Count);
                foreach (var shape in entity.ReferenceShapes)
                {
                    Add(shape.ComponentType); Add(shape.Path); Number((int) shape.Kind); Add(shape.DeclaredType);
                    Add(shape.RuntimeType == null ? "0" : "1"); Add(shape.RuntimeType ?? string.Empty);
                    Add(shape.IsNull ? "1" : "0"); Add(shape.Count?.ToString(CultureInfo.InvariantCulture) ?? "none");
                }
                Number(entity.ReferenceSets.Count);
                foreach (var set in entity.ReferenceSets)
                { Add(set.ComponentType); Add(set.Path); Number((int) set.Kind); Add(set.NullableElements ? "1" : "0"); Add(set.IsNull ? "1" : "0"); }
                Number(entity.References.Count);
                foreach (var reference in entity.References)
                { Add(reference.ComponentType); Number((int) reference.Kind); Number(reference.TargetYamlUid); }
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
