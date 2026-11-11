using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectLibrarySystem
{
    private const int MaximumClosureBytes = 201_326_592;
    private sealed class StoredResource
    {
        public StoredResource() { }
        public string Path = string.Empty;
        public string Fingerprint = string.Empty;
        public byte[] Bytes = [];
    }
    private sealed class StoredNativeClosure
    {
        public StoredNativeClosure() { }
        public List<KsProcgenPrototypeBody> Bodies = [];
        public List<KsProcgenPrototypeVariantMembership> VariantMemberships = [];
        public List<KsProcgenPrototypeDependencyBody> Dependencies = [];
        public List<KsProcgenPrototypeAbstractTemplate> Templates = [];
        public List<KsProcgenResourceReference> ResourceReferences = [];
        public List<string> InputGaps = [];
        public List<StoredResource> Resources = [];
    }
    private sealed class ClosureBudget(CancellationToken cancellationToken)
    {
        private long _bytes;
        private int _entries;
        internal void Entry()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++_entries > 131_072) throw new KsProcgenCapturedPrototypeException("ProjectClosureEntryBudget");
        }
        internal void Bytes(int count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count < 0 || count > MaximumClosureBytes - _bytes) throw new KsProcgenCapturedPrototypeException("ProjectClosureByteBudget");
            _bytes += count;
        }
        internal void Text(string value) => Bytes(StrictUtf8.GetByteCount(value));
    }

    private static StoredNativeClosure CaptureNativeClosure(KsProcgenPrototypeManifest native, CancellationToken cancellationToken)
    {
        var saved = new StoredNativeClosure
        {
            Bodies = native.Bodies.ToList(), Dependencies = native.Dependencies.ToList(), Templates = native.AbstractTemplates.ToList(),
            ResourceReferences = native.ResourceReferences.ToList(), InputGaps = native.NativeInputPreflightGaps.ToList(),
            VariantMemberships = native.VariantMemberships.ToList(),
        };
        var budget = new ClosureBudget(cancellationToken);
        ChargeClosureRecords(saved, budget);
        foreach (var resource in native.Resources)
        {
            budget.Entry(); budget.Text(resource.Path); budget.Bytes(resource.ByteCount);
            saved.Resources.Add(new() { Path = resource.Path, Fingerprint = resource.Sha256, Bytes = resource.CopyBytes() });
        }
        return saved;
    }

    private static void ChargeClosureRecords(StoredNativeClosure saved, ClosureBudget budget)
    {
        if (saved?.Bodies == null || saved.VariantMemberships == null || saved.Dependencies == null || saved.Templates == null ||
            saved.ResourceReferences == null || saved.InputGaps == null || saved.Resources == null)
            throw new KsProcgenCapturedPrototypeException("InvalidProjectNativeClosure");
        var variants = new HashSet<(string Kind, string Id)>();
        foreach (var membership in saved.VariantMemberships)
        {
            budget.Entry();
            if (membership == null || !variants.Add((membership.Kind, membership.PrototypeId)))
                throw new KsProcgenCapturedPrototypeException("InvalidProjectVariantMembership");
            budget.Text(membership.Kind); budget.Text(membership.PrototypeId); budget.Text(membership.CanonicalCollection);
        }
        foreach (var body in saved.Bodies)
        { budget.Entry(); budget.Text(body.PrototypeId); budget.Text(body.CanonicalBody); budget.Text(body.CanonicalDeclaration); budget.Text(body.CanonicalMetadata); }
        foreach (var body in saved.Dependencies)
        { budget.Entry(); budget.Text(body.Kind); budget.Text(body.PrototypeId); budget.Text(body.RuntimeType); budget.Text(body.CanonicalBody); budget.Text(body.CanonicalDeclaration); }
        foreach (var body in saved.Templates)
        { budget.Entry(); budget.Text(body.Kind); budget.Text(body.PrototypeId); budget.Text(body.RuntimeType); budget.Text(body.CanonicalFields); budget.Text(body.CanonicalInspection); }
        foreach (var reference in saved.ResourceReferences)
        { budget.Entry(); budget.Text(reference.Path); if (reference.State != null) budget.Text(reference.State); }
        foreach (var gap in saved.InputGaps) { budget.Entry(); budget.Text(gap); }
    }

    private static void ValidateNativeClosure(StoredNativeClosure saved, CancellationToken cancellationToken)
    {
        var budget = new ClosureBudget(cancellationToken);
        ChargeClosureRecords(saved, budget);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var resource in saved.Resources)
        {
            budget.Entry();
            if (resource == null || resource.Bytes == null || !paths.Add(resource.Path))
                throw new KsProcgenCapturedPrototypeException("InvalidProjectClosureResource");
            budget.Text(resource.Path); budget.Bytes(resource.Bytes.Length);
            if (Convert.ToHexString(SHA256.HashData(resource.Bytes)) != resource.Fingerprint)
                throw new KsProcgenCapturedPrototypeException("ProjectClosureResourceDrift");
        }
    }

    private static void CompareNativeClosure(StoredNativeClosure saved, KsProcgenPrototypeManifest fresh,
        CancellationToken cancellationToken)
    {
        if (!saved.VariantMemberships.SequenceEqual(fresh.VariantMemberships) ||
            !saved.Bodies.SequenceEqual(fresh.Bodies) || !saved.Dependencies.SequenceEqual(fresh.Dependencies) ||
            !saved.Templates.SequenceEqual(fresh.AbstractTemplates) || !saved.ResourceReferences.SequenceEqual(fresh.ResourceReferences) ||
            !saved.InputGaps.SequenceEqual(fresh.NativeInputPreflightGaps) || saved.Resources.Count != fresh.Resources.Count)
            throw new KsProcgenCapturedPrototypeException("ProjectNativeClosureDrift");
        foreach (var pair in saved.Resources.Zip(fresh.Resources))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Exact bytes/paths are the authority; stored fingerprints only detect corruption early.
            if (pair.First.Path != pair.Second.Path || !pair.Second.SameBytes(new KsProcgenCapturedResource(pair.First.Path,
                    pair.First.Bytes, pair.First.Fingerprint)))
                throw new KsProcgenCapturedPrototypeException("ProjectNativeClosureResourceDrift");
        }
    }
}
