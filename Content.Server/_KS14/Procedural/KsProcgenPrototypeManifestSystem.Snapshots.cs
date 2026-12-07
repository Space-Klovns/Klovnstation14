using System.Linq;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;

namespace Content.Server._KS14.Procedural;

internal sealed class KsProcgenCapturedPrototypeException(string code, string? detail = null)
    : Exception(detail == null ? code : code + ": " + detail)
{
    public string Code { get; } = code;
}

public sealed partial class KsProcgenPrototypeManifestSystem
{
    [Dependency] private SharedTransformSystem _capturedTransforms = default!;
    private bool TryCreatePrototypeSnapshotObservedCore(KsProcgenPrototypeManifest manifest, string id,
        out EntityPrototype? snapshot, out KsProcgenIssue? issue, CancellationToken cancellationToken = default,
        Func<bool>? readInputWork = null)
    {
        snapshot = null; issue = null;
        var body = manifest.Bodies.FirstOrDefault(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == id);
        if (body == null)
        { issue = new("UncapturedPrototypeReference", "Captured allocation needs an entity body in the manifest."); return false; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryDecodeCanonicalBody(body.CanonicalBody, manifest.Limits, out var node, out var code, cancellationToken: cancellationToken) ||
                !TryDecodeCanonicalBody(body.CanonicalMetadata, manifest.Limits, out var metadataNode, out code, cancellationToken: cancellationToken))
            { issue = new(code!, "Captured prototype data is not a valid bounded canonical image."); return false; }
            if (node is not MappingDataNode || metadataNode is not MappingDataNode metadata ||
                !metadata.TryGet<SequenceDataNode>("categories", out var categories) || categories.Count > manifest.Limits.MaximumCategoriesPerEntity)
            { issue = new("UnsupportedCapturedPrototypeMetadata", "Captured metadata requires a bounded category registry."); return false; }
            var work = new CaptureWork(manifest.Limits, cancellationToken: cancellationToken, readCheckpoint: _readOperations.ReadCheckpoint)
                { ReadInputAllowance = readInputWork };
            var context = new PrototypeContext(_serializationManager, cancellationToken: cancellationToken);
            var decoded = ReadCapturedInput<EntityPrototype>(node, context, work);
            if (decoded.ID != id || decoded.Abstract)
            { issue = new("CapturedPrototypeIdentityMismatch", "Decoded prototype identity must match a concrete captured entity."); return false; }
            _ = ReadCapturedInput<bool>(metadata["hideSpawnMenu"], context, work);
            foreach (var category in categories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _ = ReadCapturedInput<EntityCategoryPrototype>(category, context, work);
            }
            if (!metadata.TryGet<MappingDataNode>("componentNetSync", out var network) || network.Count != decoded.Components.Count)
            { issue = new("UnsupportedCapturedPrototypeMetadata", "Every blueprint component needs its captured network flag."); return false; }
            foreach (var (name, entry) in decoded.Components)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!network.TryGetValue(name, out var flag))
                { issue = new("UnsupportedCapturedPrototypeMetadata", "Captured network flag identities must match blueprint components."); return false; }
                var enabled = ReadCapturedInput<bool>(flag, context, work);
                entry.Component.NetSyncEnabled = enabled;
                if (entry.Component.NetSyncEnabled != enabled)
                { issue = new("UnsupportedCapturedPrototypeMetadata", "Captured network flags are incompatible with the native component registration."); return false; }
            }
            // This detached object is a component blueprint, never native instance metadata.
            // Resolved hide/category metadata stays in the manifest and is checked on the native
            // prototype at placement/readback; public engine APIs intentionally own those setters.
            if (!MatchesSnapshot(manifest, decoded, out issue, includeMetadata: false, cancellationToken: cancellationToken)) return false;
            work.CheckReadInputs();
            cancellationToken.ThrowIfCancellationRequested();
            snapshot = decoded; return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { issue = new("PrototypeSnapshotCancelled", "Captured prototype reconstruction or inspection was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Captured prototype data cannot be completed through supported public codecs."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Captured prototype reconstruction failed: {exception}");
            issue = new("UnsupportedCapturedPrototype", "Captured data could not reconstruct an independent prototype image."); return false;
        }
    }

    private bool MatchesSnapshotObservedCore(KsProcgenPrototypeManifest manifest, EntityPrototype prototype, out KsProcgenIssue? issue,
        bool includeMetadata = true, CancellationToken cancellationToken = default)
    {
        issue = null;
        var expected = manifest.Bodies.FirstOrDefault(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == prototype.ID);
        if (expected == null)
        { issue = new("UncapturedPrototypeReference", "The instance metadata references an uncaptured prototype."); return false; }
        try
        {
            var context = new PrototypeContext(_serializationManager, cancellationToken: cancellationToken); var work = new CaptureWork(manifest.Limits, cancellationToken: cancellationToken, readCheckpoint: _readOperations.ReadCheckpoint);
            var node = WriteCapturedData(prototype.GetType(), prototype, context, manifest.Limits);
            var canonical = new StringBuilder();
            var canonicalMetadata = new StringBuilder();
            if (includeMetadata &&
                (!TryMetadataNode(prototype, manifest.Limits, context, out var metadata, out issue) ||
                 !work.Write(metadata!, canonicalMetadata, 0)))
            {
                issue ??= new(work.IssueCode!, "Snapshot metadata inspection exceeds its captured allowance.");
                return false;
            }
            if (!work.Write(node, canonical, 0, normalizeEntity: true))
            { issue = new(work.IssueCode!, "Snapshot inspection exceeds the captured structural allowance."); return false; }
            cancellationToken.ThrowIfCancellationRequested();
            if (canonical.ToString() == expected.CanonicalBody &&
                (!includeMetadata || canonicalMetadata.ToString() == expected.CanonicalMetadata))
            {
                if (includeMetadata && !MatchesEntityVariantMembership(manifest, prototype.ID, work, cancellationToken))
                { issue = new("CapturedPrototypeVariantDrift", "The native prototype variant association differs from its captured receipt."); return false; }
                return true;
            }
            issue = new("CapturedPrototypeRoundtripDrift", "Reconstructed or instance prototype data differs from its captured image."); return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { issue = new("PrototypeSnapshotCancelled", "Captured prototype reconstruction or inspection was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Instance prototype data cannot be completed through supported public codecs."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Captured prototype inspection failed: {exception}");
            issue = new("UnsupportedCapturedPrototype", "Instance prototype defaults could not be inspected."); return false;
        }
    }

    private DataNode WriteCapturedData(Type type, object value, PrototypeContext context, KsProcgenPrototypeManifestLimits limits) =>
        new KsProcgenCapturedDataWriter(_serializationManager, context, limits.TraversalNodesPerImage, limits.MaximumDepth,
            cancellationToken: context.CancellationToken, inputPreflightGap: context.ObserveInputPreflightGap,
            captureTraversalWork: context.CaptureTraversalWork, readCheckpoint: _readOperations.ReadCheckpoint).Write(type, value);

    internal EntityUid SpawnCaptured(KsProcgenPrototypeManifest manifest, string id, EntityCoordinates coordinates)
    {
        // Native metadata remains engine-owned. Component defaults come from the detached image,
        // with the retained manifest auditing the native metadata rather than mutating its setters.
        if (!TryCreatePrototypeSnapshot(manifest, id, out var snapshot, out var issue))
            throw new KsProcgenCapturedPrototypeException(issue!.Code);
        // Snapshot readers can invoke custom code. Audit native identity again before entering
        // the public load path, whose metadata/component-set bookkeeping still uses that identity.
        if (!MatchesBody(manifest, KsProcgenPrototypeBodyKind.Entity, id, out issue))
            throw new KsProcgenCapturedPrototypeException(issue!.Code);
        // Feed the private complete registry into the public native load path. Loading live
        // defaults first and copying captured values over them invokes component loading twice
        // and exposes those live defaults to the first add/copy callbacks.
        var entityUid = EntityManager.CreateEntityUninitialized(id, overrides: snapshot!.Components);
        try
        {
            var components = new KsProcgenPrototypeComponentAudit(manifest, EntityManager, Factory);
            if (components.Inspect(id, entityUid) is { } loadIssue)
                throw new KsProcgenCapturedPrototypeException(loadIssue);
            if (!TryComp(entityUid, out TransformComponent? transform) ||
                !TryComp(entityUid, out MetaDataComponent? metadata) || metadata.EntityPrototype == null ||
                !MatchesSnapshot(manifest, metadata.EntityPrototype, out issue))
                throw new KsProcgenCapturedPrototypeException(issue?.Code ?? "CapturedPrototypeIdentityMismatch");
            _capturedTransforms.SetCoordinates(entityUid, transform, coordinates, unanchor: false);
            EntityManager.InitializeAndStartEntity(entityUid);
            if (components.Inspect(id, entityUid) is { } startupIssue)
                throw new KsProcgenCapturedPrototypeException(startupIssue);
            return entityUid;
        }
        catch
        {
            Del(entityUid);
            throw;
        }
    }
}
