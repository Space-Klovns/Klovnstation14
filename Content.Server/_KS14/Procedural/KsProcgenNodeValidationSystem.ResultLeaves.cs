using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    private enum ResultLeafKind : byte { Validated, Inconclusive, Error, MissingField, UninspectedComponent, WorldReference }

    private sealed record ResultLeafImage(ValidationNode Source, DataNode Data, ValidationNode Origin, DataNode DataOrigin,
        ResultLeafKind Kind, string? Reason = null, bool AlwaysRelevant = true, Type? FieldType = null,
        string? ComponentName = null, bool Ignored = false);

    private static ResultLeafImage? CaptureResultLeaf(ValidationNode node, KsProcgenValidationSnapshot? provenance)
    {
        var type = node.GetType();
        DataNode data;
        ResultLeafKind kind;
        if (type == typeof(ValidatedValueNode)) { data = ((ValidatedValueNode) node).DataNode; kind = ResultLeafKind.Validated; }
        else if (type == typeof(InconclusiveNode)) { data = ((InconclusiveNode) node).DataNode; kind = ResultLeafKind.Inconclusive; }
        else if (type == typeof(ErrorNode) || type == typeof(FieldNotFoundErrorNode) ||
                 type == typeof(UninspectedRegistryComponentNode) ||
                 type == typeof(KsProcgenPrototypeManifestSystem.PrototypeWorldReferenceErrorNode))
        {
            data = ((ErrorNode) node).Node;
            kind = type == typeof(FieldNotFoundErrorNode) ? ResultLeafKind.MissingField :
                type == typeof(UninspectedRegistryComponentNode) ? ResultLeafKind.UninspectedComponent :
                type == typeof(KsProcgenPrototypeManifestSystem.PrototypeWorldReferenceErrorNode) ? ResultLeafKind.WorldReference : ResultLeafKind.Error;
        }
        else return null;
        if (data is null) return null;
        return new(node, data, provenance?.OriginalLeaf(node) ?? node, provenance?.OriginalData(data) ?? data, kind,
            Reason: (node as ErrorNode)?.ErrorReason, AlwaysRelevant: (node as ErrorNode)?.AlwaysRelevant ?? true,
            FieldType: (node as FieldNotFoundErrorNode)?.FieldType,
            ComponentName: (node as UninspectedRegistryComponentNode)?.ComponentName,
            Ignored: (node as UninspectedRegistryComponentNode)?.Ignored ?? false);
    }

    private static ValidationNode? MaterializeResultLeaf(ResultLeafImage image, DataNode data)
    {
        ValidationNode? leaf;
        switch (image.Kind)
        {
            case ResultLeafKind.Validated: return new ValidatedValueNode(data);
            case ResultLeafKind.Inconclusive: return new InconclusiveNode(data);
            case ResultLeafKind.Error:
                leaf = new ErrorNode(data, image.Reason!, alwaysRelevant: image.AlwaysRelevant); break;
            case ResultLeafKind.MissingField:
                // The native constructor formats Type. Admit runtime metadata only; never invoke
                // a custom Type delegator's formatting to rebuild an allegedly passive error.
                if (data is not ValueDataNode key || image.FieldType is null ||
                    !ReferenceEquals(image.FieldType.GetType(), typeof(int).GetType())) return null;
                leaf = new FieldNotFoundErrorNode(key, image.FieldType); break;
            case ResultLeafKind.UninspectedComponent:
                leaf = new UninspectedRegistryComponentNode(data, image.ComponentName!, image.Ignored); break;
            case ResultLeafKind.WorldReference:
                leaf = new KsProcgenPrototypeManifestSystem.PrototypeWorldReferenceErrorNode(data); break;
            default: return null;
        }
        // Preserve exact native diagnostic semantics, including subtype/relevance and reason.
        // Inconsistent metadata is unsupported rather than silently normalized during freezing.
        return leaf is ErrorNode error && error.ErrorReason == image.Reason && error.AlwaysRelevant == image.AlwaysRelevant ? leaf : null;
    }
}
