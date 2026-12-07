using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Validation;

namespace Content.Server._KS14.Procedural;

internal readonly record struct KsProcgenValidationOrigin(ValidationNode Leaf, ValidationNode OriginalLeaf,
    DataNode Data, DataNode OriginalData);

/// <summary>Passive owned results with weak identity provenance for synchronous reference observation.</summary>
internal sealed class KsProcgenValidationSnapshot : ValidationNode
{
    private readonly IReadOnlyList<ErrorNode> _errors;
    private readonly Dictionary<ValidationNode, WeakReference<ValidationNode>> _leafOrigins = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DataNode, WeakReference<DataNode>> _dataOrigins = new(ReferenceEqualityComparer.Instance);
    internal ValidationNode Tree { get; }

    internal KsProcgenValidationSnapshot(ValidationNode tree, List<ErrorNode> errors,
        IReadOnlyList<KsProcgenValidationOrigin>? origins = null)
    {
        Tree = tree; _errors = Array.AsReadOnly(errors.ToArray());
        if (origins == null) return;
        foreach (var origin in origins)
        {
            _leafOrigins.Add(origin.Leaf, new(origin.OriginalLeaf));
            _dataOrigins.TryAdd(origin.Data, new(origin.OriginalData));
        }
    }

    internal ValidationNode OriginalLeaf(ValidationNode leaf) =>
        _leafOrigins.TryGetValue(leaf, out var weak) && weak.TryGetTarget(out var original) ? original : leaf;

    internal DataNode OriginalData(DataNode data) =>
        _dataOrigins.TryGetValue(data, out var weak) && weak.TryGetTarget(out var original) ? original : data;

    public override bool Valid => _errors.Count == 0;
    public override IEnumerable<ErrorNode> GetErrors() => _errors;
}
