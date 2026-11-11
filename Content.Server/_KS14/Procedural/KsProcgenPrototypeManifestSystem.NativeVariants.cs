using System.Collections.Concurrent;
using System.Linq;
using System.Text;
using System.Threading;
using Content.Shared.Maps;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>Exact public variant-query behavior for one captured concrete prototype; not load history.</summary>
public sealed record KsProcgenPrototypeVariantMembership(string Kind, string PrototypeId, string CanonicalCollection);

public sealed partial class KsProcgenPrototypeManifestSystem
{
    private readonly ConcurrentDictionary<Type, INativeVariantReader> _nativeVariantReaders = new();

    private interface INativeVariantReader
    {
        KsProcgenPrototypeVariantMembership Read(IPrototypeManager manager, string kind, string id,
            CaptureWork work, ReferenceWork? references, CancellationToken cancellationToken);
    }

    private sealed class NativeVariantReader<T> : INativeVariantReader where T : class, IPrototype
    {
        public NativeVariantReader() { }

        public KsProcgenPrototypeVariantMembership Read(IPrototypeManager manager, string kind, string id,
            CaptureWork work, ReferenceWork? references, CancellationToken cancellationToken)
        {
            SpendNativeVariant(work, cancellationToken);
            // The engine owns this query. Inspect only its public result, without reading private
            // variant tables or treating omitted/unloaded members as historical source evidence.
            var available = manager.TryGetVariantCollection<T>(new ProtoId<T>(id), out var members);
            if (available && members == null)
                throw new KsProcgenCapturedPrototypeException("InvalidPrototypeVariantCollection");
            var values = new SequenceDataNode { IsNull = members == null };
            var ids = new List<string>();
            if (members != null)
            {
                if (members.Count > work.Limits.MaximumReferences)
                    throw new KsProcgenCapturedPrototypeException("PrototypeVariantCollectionBudget");
                foreach (var member in members)
                {
                    SpendNativeVariant(work, cancellationToken);
                    if (!SourceId(member.Id)) throw new KsProcgenCapturedPrototypeException("InvalidPrototypeVariantMember");
                    ids.Add(member.Id);
                    values.Add(new ValueDataNode(member.Id));
                }
            }
            var image = new MappingDataNode
            {
                { "available", new ValueDataNode(available ? "true" : "false") },
                { "members", values },
            };
            var canonical = new StringBuilder();
            if (!work.Write(image, canonical, 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            var text = canonical.ToString();
            // Keep false results and their nullable output distinct too; callers can observe both.
            // Each distinct ordered result contributes discovery edges once. Per-member queries
            // are still checked separately, including asymmetric associations after native reloads.
            if (references != null && ids.Count > 0 && work.NativeVariantReferenceGroups.Add((kind, text)))
            foreach (var member in ids)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (typeof(T) == typeof(EntityPrototype)) references.Add(KsProcgenPrototypeBodyKind.Entity, member);
                else if (typeof(T) == typeof(ContentTileDefinition)) references.Add(KsProcgenPrototypeBodyKind.Tile, member);
                else references.AddDependency(kind, member);
                if (references.Issue != null) throw new KsProcgenCapturedPrototypeException(references.Issue.Code);
            }
            return new(kind, id, text);
        }
    }

    private static void SpendNativeVariant(CaptureWork work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!work.SpendValidation()) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
    }

    private INativeVariantReader NativeVariantReaderFor(Type type) => _nativeVariantReaders.GetOrAdd(type,
        static kind => (INativeVariantReader) Activator.CreateInstance(typeof(NativeVariantReader<>).MakeGenericType(kind))!);

    private void CaptureNativeVariantMembership(Type type, string kind, string id, CaptureWork work,
        ReferenceWork references, CancellationToken cancellationToken)
    {
        if (work.NativeVariantMemberships.Count >= work.Limits.MaximumDefinitions)
            throw new KsProcgenCapturedPrototypeException("PrototypeVariantMembershipBudget");
        work.NativeVariantMemberships.Add(NativeVariantReaderFor(type).Read(ProtoMan, kind, id, work, references, cancellationToken));
    }

    private bool MatchesEntityVariantMembership(KsProcgenPrototypeManifest manifest, string id,
        CaptureWork work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ProtoMan.TryGetKindFrom(typeof(EntityPrototype), out var kind)) return false;
        var expected = manifest.VariantMemberships.FirstOrDefault(membership =>
            membership.Kind == kind && membership.PrototypeId == id);
        if (expected == null) return false;
        var fresh = NativeVariantReaderFor(typeof(EntityPrototype)).Read(ProtoMan, kind, id,
            work, references: null, cancellationToken: cancellationToken);
        return fresh == expected;
    }

    private void CheckNativeVariantMemberships(CaptureWork work, CancellationToken cancellationToken)
    {
        foreach (var retained in work.NativeVariantMemberships)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ProtoMan.TryGetKindType(retained.Kind, out var type))
                throw new KsProcgenCapturedPrototypeException("PrototypeVariantCollectionDrift");
            var fresh = NativeVariantReaderFor(type).Read(ProtoMan, retained.Kind, retained.PrototypeId,
                work, references: null, cancellationToken: cancellationToken);
            if (fresh != retained) throw new KsProcgenCapturedPrototypeException("PrototypeVariantCollectionDrift");
        }
    }
}
