using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed partial class KsProcgenAuthoredDocumentSystem
{
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private KsProcgenNodeValidationSystem _validation = default!;

    /// <summary>Compile only the closed interior-draft grammar; never register native prototypes.</summary>
    public bool TryImportContent(KsProcgenAuthoredDocument document, out KsProcgenContentDraft? draft,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        draft = null;
        if (!TryReadSpec<KsProcgenContentDraftSpec>(document, "Content", out var spec, out issue, cancellationToken) ||
            !KsProcgenContentDraft.TrySnapshot(spec!, out draft, out issue)) return false;
        return CompleteImport(ref draft, out issue, cancellationToken);
    }

    public bool TryExportContent(KsProcgenContentDraft draft, out KsProcgenAuthoredDocument? document,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        document = null; issue = null;
        if (draft == null)
        { issue = new("InvalidAuthoredContent", "A captured content draft is required."); return false; }
        if (!TryWriteSpec(draft.CopySpec(), "Content", out var source, out issue, cancellationToken) ||
            !TryImportContent(source!, out var restored, out issue, cancellationToken: cancellationToken) ||
            !TryMatchContent(draft, restored!, out issue, cancellationToken: cancellationToken)) return false;
        document = source; return true;
    }

    /// <summary>Hashes are a fast rejection only; compare complete canonical typed images on success.</summary>
    public bool TryMatchContent(KsProcgenContentDraft expected, KsProcgenContentDraft actual, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        issue = null;
        if (expected == null || actual == null || expected.DocumentId != actual.DocumentId ||
            expected.Revision != actual.Revision || expected.DeclarationHash != actual.DeclarationHash)
        { issue = new("AuthoredContentRoundtripDrift", "Content source changed its captured draft identity or semantics."); return false; }
        return TryMatchSpecs(expected.CopySpec(), actual.CopySpec(), "Content", out issue, cancellationToken);
    }

    private sealed class ContentContext : ISerializationContext, IKsProcgenNativeInputGuardContext, ITypeValidator<EntProtoId, ValueDataNode>
    {
        public ContentContext(ISerializationManager serialization)
        {
            SerializerProvider = new(serialization);
            SerializerProvider.RegisterSerializer(this);
            KsProcgenNativeInputGuard.Register(SerializerProvider);
            SerializerProvider.RegisterSerializer(typeof(PrototypeIdSyntaxValidator<>));
        }
        public KsProcgenNativeInputGuard? InputGuard { get; set; }
        public bool WritingReadingPrototypes => true;
        public SerializationManager.SerializerProvider SerializerProvider { get; }
        public ValidationNode Validate(ISerializationManager serializationManager, ValueDataNode node,
            IDependencyCollection dependencies, ISerializationContext? context = null) => Identifier(node);
    }

    private static ValidationNode Identifier(ValueDataNode node) => !node.IsNull && !string.IsNullOrWhiteSpace(node.Value) &&
        node.Value.Length <= 256 && !node.Value.Any(char.IsControl) ? new ValidatedValueNode(node) :
        new ErrorNode(node, "Prototype identifiers must be bounded nonempty text.");

    private sealed class PrototypeIdSyntaxValidator<T> : ITypeValidator<ProtoId<T>, ValueDataNode> where T : class, IPrototype
    {
        public PrototypeIdSyntaxValidator() { }
        public ValidationNode Validate(ISerializationManager serializationManager, ValueDataNode node,
            IDependencyCollection dependencies, ISerializationContext? context = null) => Identifier(node);
    }
}
